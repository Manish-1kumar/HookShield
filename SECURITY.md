# Security policy

This policy applies to the HookShield repository.

## Reporting a vulnerability

**Please do not report security vulnerabilities in public issues, discussions or pull requests.**

Use GitHub's private vulnerability reporting:
1. Open the **Security** tab of this repository.
2. Choose **Report a vulnerability**.

Or go to `https://github.com/Manish-1kumar/HookShield/security/advisories/new`. The report stays private between you and
the maintainers until a fix is released. This is the only reporting channel; there is no email address.

Please include:
- the package and version;
- the .NET version;
- what the issue is and what an attacker could do with it;
- the steps or a minimal project to reproduce it.

## What happens next

| Step | Target |
|---|---|
| Acknowledgement | Within 7 days |
| Assessment and a proposed disclosure timeline | Within 14 days |
| Fix for a confirmed critical issue | Within 14 days of confirmation |
| Fix for other confirmed issues | In the next release |
| Disclosure | A GitHub Security Advisory, with a CVE where one applies |

Reporters are credited in the advisory and the release notes unless they prefer not to be.

## Supported versions

| Product stage | Versions that receive security fixes |
|---|---|
| Before 1.0 | The latest minor release only |
| From 1.0 | The latest minor release, plus the previous minor release for 6 months after its successor ships |

## Practices in HookShield

- Signing and verification use the official `StandardWebhooks.StandardWebhooks` library. The format is not re-implemented.
- Signing secrets, payloads and raw signatures are never logged.
- Verification rejects a missing header, a timestamp more than 5 minutes from now, and a signature mismatch.
- A bad incoming request returns `400 Bad Request` and does not call the handler.
- Packages are published only through nuget.org Trusted Publishing (OIDC) from a protected, reviewed workflow. No API keys
  are stored in the repository.
