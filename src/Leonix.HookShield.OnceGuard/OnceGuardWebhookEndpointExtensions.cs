using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using Leonix.HookShield.AspNetCore;
using Leonix.OnceGuard;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Leonix.HookShield.OnceGuard;

/// <summary>ASP.NET Core endpoint helpers for incoming webhooks with durable replay protection through OnceGuard.</summary>
public static class OnceGuardWebhookEndpointExtensions
{
    private const int MaxScopeLength = 100;
    private const int MaxWebhookIdLength = 200;

    /// <summary>
    /// Maps a POST endpoint that verifies a Standard Webhooks signature, then claims the <c>webhook-id</c> with OnceGuard
    /// in a database transaction and runs the handler inside that transaction.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <param name="pattern">The route pattern, for example <c>/hooks/orders</c>.</param>
    /// <param name="verifier">The verifier for the webhook secret.</param>
    /// <param name="guard">The OnceGuard instance registered in the application.</param>
    /// <param name="dataSource">The data source for the database that holds the OnceGuard keys and the business data. The helper opens the connection and owns it.</param>
    /// <param name="scope">The OnceGuard scope for this endpoint. Use one scope per webhook type or endpoint, 1 to 100 characters.</param>
    /// <param name="handler">Handles the claimed webhook. Write business data through the given connection and transaction. Do not commit, roll back or dispose them: the helper commits after the handler returns and rolls back when it throws.</param>
    /// <returns>The endpoint convention builder.</returns>
    /// <remarks>
    /// <list type="bullet">
    /// <item>The key is <c>(scope, webhook-id)</c>. The fingerprint is the SHA-256 hash of the payload text.</item>
    /// <item>First delivery: the handler runs and the helper commits the claim with the business writes. Returns
    /// <c>204 No Content</c>.</item>
    /// <item>Duplicate delivery: the handler does not run. Returns <c>204 No Content</c> so the sender stops retrying.</item>
    /// <item>Same <c>webhook-id</c> with a different payload: the handler does not run. Returns <c>409 Conflict</c>.</item>
    /// <item>Missing or wrong signature, a stale timestamp, or a webhook ID that OnceGuard cannot store: the handler
    /// does not run. Returns <c>400 Bad Request</c>.</item>
    /// <item>A handler exception rolls back the claim and the business writes, then returns <c>500</c>. The sender
    /// retries with the same ID and the webhook is processed again.</item>
    /// </list>
    /// Retention is <see cref="OnceGuardOptions.DefaultRetention"/> (7 days by default). It must be longer than the
    /// sender's retry window.
    /// </remarks>
    /// <example>
    /// <code>
    /// app.MapHookShieldOnceGuardWebhook(
    ///     "/hooks/orders",
    ///     new WebhookVerifier(secret),
    ///     app.Services.GetRequiredService&lt;IOnceGuard&gt;(),
    ///     app.Services.GetRequiredService&lt;NpgsqlDataSource&gt;(),
    ///     "webhooks.orders",
    ///     async (webhook, connection, transaction, ct) =&gt;
    ///     {
    ///         await Orders.UpsertAsync(connection, transaction, webhook.Payload, ct);
    ///     });
    /// </code>
    /// </example>
    public static IEndpointConventionBuilder MapHookShieldOnceGuardWebhook(
        this IEndpointRouteBuilder endpoints,
        string pattern,
        WebhookVerifier verifier,
        IOnceGuard guard,
        DbDataSource dataSource,
        string scope,
        Func<WebhookEvent, DbConnection, DbTransaction, CancellationToken, Task> handler)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);
        ArgumentNullException.ThrowIfNull(verifier);
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        ArgumentNullException.ThrowIfNull(handler);
        ValidateScope(scope);

        return endpoints.MapPost(pattern, async (HttpContext context) =>
        {
            var webhook = await WebhookRequest.ReadVerifiedAsync(context, verifier).ConfigureAwait(false);
            if (webhook is null || !IsValidWebhookId(webhook.WebhookId))
            {
                return Results.BadRequest();
            }

            var cancellationToken = context.RequestAborted;
            var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var connectionScope = connection.ConfigureAwait(false);
            var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using var transactionScope = transaction.ConfigureAwait(false);

            var fingerprint = SHA256.HashData(Encoding.UTF8.GetBytes(webhook.Payload));
            var claim = await guard.TryClaimAsync(
                transaction,
                new IdempotencyKey(scope, webhook.WebhookId),
                new ClaimOptions { Fingerprint = fingerprint },
                cancellationToken).ConfigureAwait(false);

            if (claim.Status == ClaimStatus.Duplicate)
            {
                return Results.NoContent();
            }

            if (claim.Status == ClaimStatus.FingerprintMismatch)
            {
                return Results.Conflict();
            }

            try
            {
                await handler(webhook, connection, transaction, cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await RollbackQuietlyAsync(transaction).ConfigureAwait(false);
                throw;
            }

            return Results.NoContent();
        });
    }

    private static bool IsValidWebhookId(string webhookId)
        => !string.IsNullOrEmpty(webhookId)
            && webhookId.Length <= MaxWebhookIdLength
            && !webhookId.Contains('\0', StringComparison.Ordinal);

    private static void ValidateScope(string scope)
    {
        if (scope.Length > MaxScopeLength)
        {
            throw new ArgumentException($"The scope can be at most {MaxScopeLength} characters.", nameof(scope));
        }

        if (scope.Contains('\0', StringComparison.Ordinal))
        {
            throw new ArgumentException("The scope must not contain U+0000.", nameof(scope));
        }
    }

    private static async Task RollbackQuietlyAsync(DbTransaction transaction)
    {
        try
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            // The transaction is already completed or its connection is gone. Disposing it finishes the cleanup.
        }
        catch (DbException)
        {
            // The connection failed. The database rolls the transaction back when the session ends.
        }
    }
}
