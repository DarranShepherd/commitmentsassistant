# Contributing

Thanks for your interest in Commitments Assistant. This is an experimental, single-user
local application; contributions are welcome but please keep the project's principles in mind.

## Principles

- **Local-first and private.** No cloud services, no telemetry, delegated Graph access only.
- **The classifier suggests; it never acts.** Keep ingestion, detection, classification,
  reconciliation, Markdown writing, notifications, and persistence behind clear boundaries.
  The model returns structured data only — application code decides what to do.
- **Never log sensitive content.** No message/email bodies, tokens, or sensitive prompts.

## Development setup

- **.NET 10 SDK** on Windows 10/11.
- Build: `dotnet build CommitmentsAssistant.slnx`
- Test: `dotnet test CommitmentsAssistant.slnx`
- Run: `dotnet run --project src/CommitmentsAssistant.App`

See the README for Entra app registration, LM Studio, and Obsidian setup.

## Pull requests

1. Open an issue first for anything non-trivial so the approach can be discussed.
2. Keep changes focused; match the surrounding code style.
3. **Add or update tests.** The deterministic detection, reconciliation, routing, Markdown,
   and classification-validation logic are all unit-tested — new behaviour should be too.
4. Ensure `dotnet test CommitmentsAssistant.slnx` passes.
5. Do not include real message content, personal data, tenant IDs, or secrets in code,
   tests, samples, or fixtures. Use neutral, invented examples.

## Reporting bugs

Open an issue with steps to reproduce and relevant **redacted** logs. For security issues,
follow [SECURITY.md](SECURITY.md) instead of filing a public issue.

## License

By contributing, you agree that your contributions are licensed under the project's
[MIT License](LICENSE).
