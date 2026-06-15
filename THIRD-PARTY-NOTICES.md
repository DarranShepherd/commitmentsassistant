# Third-Party Notices

Commitments Assistant uses the following third-party packages. Each remains under its own
license; this file is provided for attribution. Refer to each project for full license text.

| Package | Purpose | License |
|---|---|---|
| Microsoft.EntityFrameworkCore.Sqlite | SQLite persistence (operational state) | MIT |
| Microsoft.Extensions.Hosting / .Http / .DependencyInjection / .Logging.Abstractions | Generic host, DI, HttpClient, logging | MIT |
| Microsoft.Graph | Microsoft Graph SDK (Outlook + Teams ingestion) | MIT |
| Microsoft.Identity.Client (MSAL) | Delegated authentication | MIT |
| Microsoft.Identity.Client.Extensions.Msal | Encrypted token-cache persistence (DPAPI) | MIT |
| Microsoft.Toolkit.Uwp.Notifications | Native Windows toast notifications | MIT |
| SQLitePCLRaw (transitive via EF Core SQLite) | Native SQLite bindings | Apache-2.0 |
| Serilog.Extensions.Hosting / Serilog.Sinks.File / Serilog.Formatting.Compact | Structured local file logging | Apache-2.0 |
| xUnit (test only) | Unit testing framework | Apache-2.0 / MIT |
| coverlet.collector (test only) | Code coverage | MIT |

SQLite itself is in the public domain.

This list reflects the direct dependencies declared in the project files; transitive
dependencies carry their own licenses, the large majority of which are MIT or Apache-2.0.
Run `dotnet list package --include-transitive` for the full resolved set.
