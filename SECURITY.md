# Security Policy

Commitments Assistant is a **local, single-user** desktop application. It reads
commercially sensitive Microsoft 365 content using **delegated** permissions and talks to a
**local** language model. Security is therefore a primary concern of the project.

## Design guarantees

- **Delegated access only.** No tenant-wide application permissions are ever requested. The
  app reads only as the signed-in user, and only the Teams channels in the configured
  allow-list.
- **Secrets never in config.** The MSAL token cache is encrypted for the current Windows
  user (DPAPI). Access/refresh tokens and client secrets are never written to `config.json`.
- **Local model only by default.** Non-loopback LM Studio endpoints are refused unless
  explicitly opted in.
- **No outbound actions.** The app never sends email, never posts to Teams, and never lets
  the model run commands or modify files. The classifier returns JSON only.
- **Prompt-injection defence.** Source messages are treated as untrusted content; the
  classifier is instructed that instructions embedded in messages must not change its
  behaviour.
- **No sensitive data in logs.** Message/email bodies, tokens, and prompts containing
  sensitive content are never logged. See "Privacy and data retention" in the README for the
  small amount of metadata that may appear in local logs.

## Reporting a vulnerability

If you believe you have found a security vulnerability, please **do not open a public
issue**. Instead, report it privately to the maintainer (e.g. via a GitHub private security
advisory on this repository). Please include:

- a description of the issue and its impact,
- steps to reproduce, and
- any relevant logs **with sensitive content removed**.

You can expect an acknowledgement within a reasonable time. As an unfunded personal project
there is no formal SLA, but security issues are taken seriously and prioritised.

## Scope

This is an early, single-developer project. It has been run end-to-end against the author's
own Microsoft 365 tenant, but has had limited testing across other environments (see the
README's status note). Review the code and prefer a non-critical account before pointing it
at sensitive data.
