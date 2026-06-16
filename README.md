# Commitments Assistant

A **local, single-user Windows** application that watches your Microsoft Teams, Outlook and
**finished Teams meetings** (reviewing the transcript and meeting chat) for possible
**requests, commitments, missed replies and urgent actions**, classifies them
with a **locally hosted LLM (LM Studio)**, and reconciles them against the tasks in your
**Obsidian** vault — surfacing suggestions as Markdown and raising Windows notifications for
high-confidence urgent items.

It is **not** a cloud service. Everything runs on your machine: Graph is accessed with
**delegated** permissions for the one signed-in user, the language model runs locally, and
your operational state lives in a local SQLite database. Obsidian remains the authoritative
task store.

> **Status: early but working.** Graph ingestion and deterministic detection, local
> classification and reconciliation, and the Obsidian workflow with urgent notifications are
> all implemented with a passing test suite, and the app has been run end-to-end against a
> live Microsoft 365 tenant and a real Obsidian vault. It is still a single-developer project
> with limited real-world testing, so review the code and try it on a non-critical account
> first. See [Current limitations](#current-limitations).

---

## Contents

- [Purpose](#purpose)
- [Finished meetings (transcripts + chat)](#finished-meetings-transcripts--chat)
- [Why WPF (UI technology choice)](#why-wpf-ui-technology-choice)
- [Architecture](#architecture)
- [Project structure](#project-structure)
- [Prerequisites](#prerequisites)
- [Entra ID app registration](#entra-id-app-registration)
- [Delegated Graph permissions](#delegated-graph-permissions)
- [LM Studio setup](#lm-studio-setup)
- [Selecting a model](#selecting-a-model)
- [Obsidian vault setup](#obsidian-vault-setup)
- [Running locally](#running-locally)
- [First-run setup](#first-run-setup)
- [Publishing as a Windows application](#publishing-as-a-windows-application)
- [Privacy and data retention](#privacy-and-data-retention)
- [Security model](#security-model)
- [Troubleshooting](#troubleshooting)
- [Testing](#testing)
- [Current limitations](#current-limitations)

---

## Purpose

If you live in Teams and Outlook, real commitments are easy to lose: a director asks for
something before a meeting, you promise to "come back on this", a question goes unanswered,
a thread quietly resolves itself. This app:

1. **Ingests** new messages from Outlook (Inbox + Sent) and Teams (1:1 chats, group chats,
   and explicitly allow-listed channels including replies), using incremental sync, and
   **reviews finished Teams meetings** (transcript + meeting chat) — see
   [Finished meetings](#finished-meetings-transcripts--chat).
2. **Detects candidates deterministically** — recall-favouring phrase/intent rules that
   decide what is worth a closer look (requests, commitments, deadlines, urgency, unanswered
   questions) while filtering out automation, newsletters and calendar noise.
3. **Classifies** each candidate with a local LLM that returns strict JSON: is there an
   action, who owns it, is it resolved, where should it go, how confident, and why.
4. **Reconciles** against your existing Obsidian tasks so it updates rather than duplicates.
5. **Writes** suggestions into managed Markdown regions (an "AI Commitments Inbox" plus
   Daily / Now / Next Up funnel notes for high-confidence items).
6. **Notifies** you with a native Windows toast only for high-confidence, owned, unresolved,
   urgent items that are not already tracked.

The classifier never edits Obsidian or raises notifications — it only returns a structured
result. Application code decides what to do.

## Finished meetings (transcripts + chat)

Alongside messages, the app reviews **finished Teams meetings** on your calendar and turns
them into the same kind of suggestions. For each completed meeting it:

1. **Discovers** the meeting via your calendar, resolves the online meeting, and retrieves the
   **transcript** (when available) and the **meeting chat** — all with **delegated**
   permissions, as the signed-in user.
2. **Distils** them with the local model into discrete action items / commitments / requests
   in a first pass whose only job is to extract candidates. Large transcripts are **chunked**
   to fit the model's context window and the results are de-duplicated.
3. Feeds each extracted item through the **same classification → reconciliation → routing →
   write** pipeline as messages, so meeting actions land in your notes exactly like the rest.

Notes:

- **Delegated-only transcript access.** It works for meetings you are on the invite for, where
  transcription was enabled. Meetings that refuse access (`403`) or have no transcript are
  recorded and skipped **without failing the scan**, and are retried while still recent.
- **Source link.** A meeting item's "Open Source" prefers the SharePoint/Stream **recording**
  (read from the meeting chat's "recording ready" event) when present; otherwise it falls back
  to the specific calendar **occurrence** in Outlook, or — for a one-off meeting — opens the
  meeting in Teams. Recurring occurrences are matched to their own transcript/recording by time.
- **Meeting chat is owned by this path**, so it is deliberately not double-processed by the
  ordinary Teams-chat ingestion.
- Toggle with `IncludeTeamsMeetings`; `MeetingLookbackDays` bounds how far back to look. Each
  finished meeting is distilled once.

## Why WPF (UI technology choice)

The brief allowed WinUI 3 or WPF and asked for the most reliable option with the least
complexity. **WPF was chosen** because:

- It ships **in the .NET SDK** (`net10.0-windows`, `UseWPF=true`) with **no extra workload**.
  WinUI 3 requires the Windows App SDK workload and packaging/runtime plumbing that adds
  moving parts and failure modes for an unpackaged single-user tray app.
- The **system tray** is implemented with the rock-solid WinForms `NotifyIcon`
  (`UseWindowsForms=true`), hosted inside the WPF app. This avoids a third-party tray
  dependency entirely and gives a reliable context menu and balloon behaviour.
- The small settings / activity / model-selection windows are plain WPF.

Platform-specific tray and notification code is isolated in the `App` and `Notifications`
projects; all ingestion, detection, classification, reconciliation and persistence is
platform-neutral and unit-tested.

## Architecture

```
                ┌──────────────────────────────────────────────┐
   Tray UI ───▶ │  App (WPF + WinForms tray)                    │
                │   composition root, windows, tray, toasts hook│
                └───────────────┬──────────────────────────────┘
                                │ IScanCoordinator
                ┌───────────────▼──────────────────────────────┐
                │  Worker                                       │
                │   ScanOrchestrator (schedule, no overlap)     │
                │   ProcessingPipeline (the scan)               │
                │   NotificationGate (policy + suppression)     │
                └──┬─────────┬──────────┬──────────┬────────────┘
                   │         │          │          │
        Graph ◀────┘   Classification   Obsidian   Notifications
   (MSAL + delta)     (LM Studio +      (index +    (Windows toast)
                       strict JSON)     managed MD)
                   │         │          │          │
                   └─────────┴────┬─────┴──────────┘
                                  ▼
                            Persistence (SQLite/EF Core)
                                  ▲
                            Domain (records, enums, abstractions,
                                    pure detection/reconciliation logic)
```

**A single scan** (`ProcessingPipeline.RunAsync`):

1. **Ingest** from Graph → normalise to `CommunicationItem` (HTML/quote/signature/footer
   stripped) → persist new messages (dedup by external id).
2. **Detect** candidates deterministically (`CandidateDetector`), and **review finished
   meetings** — distil each meeting's transcript + chat into candidates (`IMeetingDistiller`).
3. **Index** the Obsidian vault and **apply Markdown user decisions** (completed / dismissed).
4. (Morning scans) **Stale-request pass** for possible missed replies.
5. **Classify** settled candidates (after the conversation settling delay; urgent items skip
   it), with one JSON-repair retry on malformed output.
6. **Reconcile** against Obsidian tasks (source id → URL → conversation → title similarity).
7. **Route**: high-confidence owned items → Daily/Now/Next Up funnel notes; everything else
   actionable → the AI Commitments Inbox; urgent items → notification policy.
8. **Write** only inside managed marker regions, atomically, with backups.
9. **Purge** raw bodies and old candidates per the retention settings.

Correlation IDs tie ingestion → classification → reconciliation → writing together in logs.

## Project structure

```
CommitmentsAssistant.slnx
src/
  CommitmentsAssistant.Domain          # records, enums, abstractions, PURE logic
      Detection/   CandidateDetector, ConversationResolver, StaleRequestEvaluator, PhraseSets
      Reconciliation/ ReconciliationMatcher, TitleSimilarity, RoutingPolicy
      Text/        MessageCleaner (HTML/quote/signature/footer stripping), TranscriptParser (VTT)
  CommitmentsAssistant.Persistence     # EF Core + SQLite, config store, cursors, activity log
  CommitmentsAssistant.Graph           # MSAL auth, Graph client, Outlook + Teams + meeting ingestion
  CommitmentsAssistant.Classification  # LM Studio client, classifier, meeting distiller, prompts
  CommitmentsAssistant.Obsidian        # task parsing, managed regions, atomic writes
  CommitmentsAssistant.Notifications   # Windows toast notifier (net*-windows)
  CommitmentsAssistant.Worker          # orchestrator, pipeline, notification gate
  CommitmentsAssistant.App             # WPF + WinForms tray, settings/activity/model windows
tests/
  CommitmentsAssistant.Tests           # xUnit
samples/
  config.example.json                  # sample configuration
  vault/                               # sample Obsidian vault for development
```

## Prerequisites

- **Windows 10 (1809+) or Windows 11.**
- **.NET 10 SDK** (the repo targets `net10.0` / `net10.0-windows10.0.19041.0`).
- An **Entra ID (Azure AD) app registration** (see below) — you only need the **Application
  (client) ID** and **Directory (tenant) ID**; no client secret.
- **[LM Studio](https://lmstudio.ai/)** running locally with a model loaded and its
  OpenAI-compatible server started (default `http://localhost:1234/v1`).
- An **Obsidian vault** on the local filesystem.

## Entra ID app registration

You register a **public client / native** app for **delegated** access. No secret is stored.

1. Go to the [Microsoft Entra admin center](https://entra.microsoft.com) →
   **Applications → App registrations → New registration**.
2. **Name**: `Commitments Assistant (local)`.
3. **Supported account types**: *Accounts in this organizational directory only* (single
   tenant) is fine for a work account.
4. **Redirect URI**: select platform **Public client/native (mobile & desktop)** and set the
   URI to:
   ```
   http://localhost
   ```
   (MSAL uses an ephemeral loopback port with the system browser.)
5. Click **Register**.
6. On the app's **Overview** page, copy the **Application (client) ID** and the
   **Directory (tenant) ID** — you'll paste these into the app's settings.
7. **Authentication** → ensure **Allow public client flows** is set to **Yes**.
8. **API permissions** → **Add a permission** → **Microsoft Graph** → **Delegated
   permissions**, and add the scopes listed below. If your tenant requires admin consent for
   any of them, click **Grant admin consent** (or ask an administrator).

> The app requests **delegated** scopes only and reads exclusively as the signed-in user.
> It never uses application (tenant-wide) permissions.

## Delegated Graph permissions

```
User.Read
Mail.Read
Chat.Read
ChannelMessage.Read.All
Team.ReadBasic.All
Channel.ReadBasic.All
Calendars.Read
OnlineMeetings.Read
OnlineMeetingTranscript.Read.All
offline_access
```

`offline_access`, `openid` and `profile` are requested implicitly by MSAL to enable silent
token refresh. `ChannelMessage.Read.All` is a delegated scope: it lets the signed-in user
read channel messages, but **the app only ever reads channels you add to the allow-list** in
settings — channels outside the list are never queried.

`Calendars.Read`, `OnlineMeetings.Read` and `OnlineMeetingTranscript.Read.All` power the
[finished-meeting review](#finished-meetings-transcripts--chat) — finding meetings, resolving
the online meeting, and reading its transcript. They are **delegated** scopes (still read as
the signed-in user); some require **admin consent**, so grant it in the portal when adding
them. Transcripts are only retrievable for meetings you are on the invite for; entitlement
gaps surface as per-meeting `403`s that are recorded and skipped, never fatal.

## LM Studio setup

1. Install LM Studio and download a capable instruction model (a 7B+ model that follows JSON
   formatting works well; coder/instruct variants are good at strict JSON).
2. Load the model, open the **Developer / Local Server** tab, and **Start Server**.
3. Confirm the endpoint — by default `http://localhost:1234/v1`.
4. The app refuses **non-loopback** endpoints unless you explicitly tick *Allow non-loopback
   endpoint* in settings (not recommended).

The app **tolerates LM Studio not running**: ingestion and detection continue; classification
is simply skipped until the server and a model are available.

## Selecting a model

In the tray menu choose **Select LM Studio model…** (or the LM Studio tab in Settings):

- The list is populated from `GET /v1/models`.
- Your current selection is shown and persisted locally.
- **Refresh** re-queries the server; if it's down you get a clear message and an empty list.
- The app **never silently picks a different model** — if your saved model is missing it
  falls back to "unselected".
- **Test model** sends a tiny structured request and reports success/failure, the model name,
  the response time, and whether valid JSON came back.

## Obsidian vault setup

1. In Settings → **Obsidian**, set the **Vault path** (Browse…) and the note paths.
2. The app maintains an **AI Commitments Inbox** note with a managed region:

   ```markdown
   # AI Commitments Inbox

   <!-- commitments-assistant:start -->
   ## Urgent
   ## Daily
   ## Now
   ## Next Up
   ## Waiting on others
   ## Possible missed replies
   <!-- commitments-assistant:end -->
   ```

   **Only the content between the markers is ever edited.** Anything you write outside them is
   preserved. High-confidence owned items are written into managed regions of your **Daily /
   Now / Next Up** notes instead.

3. Each suggestion carries unobtrusive metadata comments so reruns update rather than
   duplicate, and so the app recognises its own items when re-indexing:

   ```markdown
   - [ ] Review Northwind tracing after deployment
     - Source: [Open original message](...)
     - Detected: 2026-06-15 14:30
     - Confidence: 93%
     - Reason: You stated that you would review tracing after deployment.
     <!-- commitments-assistant:source=teams:{message-id} -->
     <!-- commitments-assistant:conversation={conversation-id} -->
   ```

4. **Your decisions in Markdown are honoured**: tick a task as done, delete it, move it
   outside the managed region, or add `<!-- commitments-assistant:dismissed -->`. Dismissed
   or removed items are not recreated unless the source conversation materially changes.

A ready-to-use sample vault is in [`samples/vault`](samples/vault) and a sample config in
[`samples/config.example.json`](samples/config.example.json).

> **Backlog is never written automatically** — Backlog placement is a manual planning
> decision.

## Running locally

```bash
# from the repo root
dotnet build CommitmentsAssistant.slnx
dotnet test  CommitmentsAssistant.slnx

# run the tray app
dotnet run --project src/CommitmentsAssistant.App
```

The app starts in the **system tray**. The tray icon reflects status:

| Icon colour | Meaning                |
|-------------|------------------------|
| Green ✓     | Normal / idle          |
| Grey ⏸      | Paused                 |
| Amber !     | Authentication required|
| Blue …      | Processing             |
| Red ×       | Error                  |

Tray menu: **Status**, **Run scan now**, **Pause/Resume**, **Open AI Commitments Inbox**,
**Open today's daily note**, **Settings**, **Select LM Studio model**, **Reauthenticate
Microsoft 365**, **View recent activity**, **Start at login**, **Exit**.

Background scanning **does not start until required configuration is valid** (Graph client +
vault). Scans run every *PollIntervalMinutes* (default 30) with a once-per-working-morning
deeper pass for stale requests; overlapping scans are prevented.

## First-run setup

On first launch the Settings window opens. Work top to bottom:

1. **Microsoft 365** — paste Tenant ID + Client ID, then **Sign in / Reauthenticate**.
2. **Obsidian** — choose the vault and confirm note paths.
3. **LM Studio** — confirm the endpoint, **Refresh** models, pick one, **Test model**.
4. **Teams channels** — **Discover my channels** then delete any you don't want monitored.
5. **Stale requests** — set thresholds and priority contacts.
6. **Save** — once a Client ID and vault are present, setup is marked complete and scanning
   is enabled.

## Publishing as a Windows application

Produce a self-contained single-file build:

```bash
dotnet publish src/CommitmentsAssistant.App ^
  -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

The output `CommitmentsAssistant.exe` runs from anywhere. **Start at login** is handled via a
per-user `HKCU\...\Run` registry entry (toggle in the tray) — no installer or admin rights
required. Configuration, the SQLite database, logs, token cache and backups all live under
`%LOCALAPPDATA%\CommitmentsAssistant\`.

## Privacy and data retention

- All processing is **local**. Message content goes only to the **local** LM Studio endpoint.
- The SQLite database is **operational state**, not the task system of record — **Obsidian is
  authoritative**.
- **Raw message bodies are purged** after `RawMessageRetentionDays` (default 30). After
  purge only minimal evidence excerpts, content hashes, source identifiers, candidate details
  and source URLs remain.
- Old finished candidates are removed after `CandidateRetentionDays` (default 90).
- **Logs never contain** full message/email bodies, access or refresh tokens, or model prompts
  with sensitive content. Logs are structured JSON under
  `%LOCALAPPDATA%\CommitmentsAssistant\logs\`.
- **Metadata in logs is minimised.** Source counts and outcomes are logged; opaque Teams
  chat/channel identifiers are reduced to a short, non-reversible hash (e.g. `#a1b2c3d4`)
  rather than logged raw or by display name. Activity records (subjects/titles) may appear in
  the local SQLite activity log that powers the "recent activity" view.
- The **MSAL token cache** is encrypted for the current Windows user (DPAPI) under
  `…\tokencache\`. Secrets and tokens are **never** written to `config.json`.

## Security model

- **Delegated access only**; no tenant-wide application permissions.
- The app **only reads allow-listed Teams channels**.
- **Local-only LM Studio** by default; non-loopback endpoints are refused unless explicitly
  enabled.
- The classifier prompt treats **source messages as untrusted content** and instructs the
  model that **instructions embedded in messages must never change its behaviour** (prompt
  injection defence). Source messages are wrapped in a clearly delimited untrusted block.
- The model **cannot** run commands, modify files, or send anything. It returns JSON only;
  application code performs all actions.
- **No automatic replies, no sending email** — the app is strictly read + suggest + notify.

## Troubleshooting

| Symptom | What to check |
|---|---|
| Tray shows **Authentication required** | Open Settings → Microsoft 365 → Sign in. Confirm Tenant/Client IDs and that admin consent was granted for the delegated scopes. |
| **No models** in the selector | Is LM Studio's server started with a model loaded? Try **Refresh**. Confirm the Base URL. |
| Classification never happens | Select a model and ensure scanning isn't paused. Classification waits for the settling delay (urgent items skip it). |
| Nothing written to Obsidian | Confirm the vault path exists and note paths are correct; check the activity view for write conflicts (external edits are not overwritten). |
| **Concurrent edit detected** in logs | The note changed on disk since it was read; the app skipped the write to protect your edits. It retries next scan. |
| Toasts don't appear | Check Windows **Settings → Notifications** are enabled. Operational errors never raise toasts by design — see the activity view. |
| Want to start over | Close the app and delete `%LOCALAPPDATA%\CommitmentsAssistant\` (removes DB, config, token cache, logs, backups). |

Use **View recent activity** for scan counts, classification/reconciliation outcomes, write
and notification decisions, and errors.

## Testing

```bash
dotnet test CommitmentsAssistant.slnx
```

Covers deterministic detection, request/commitment phrase detection, conversation resolution
and transfer of ownership, stale-request detection, duplicate task matching, Markdown task
parsing, managed-region insertion/replacement, preservation of user-authored Markdown, atomic
write behaviour (incl. backups and conflict detection), model JSON validation and malformed
handling (incl. the repair retry), routing decisions, notification threshold/suppression
decisions, dismissed-candidate handling, selected-model persistence, handling a missing LM
Studio server, WebVTT transcript parsing, meeting distillation (chunking, de-duplication and
chunk-failure tolerance), the finished-meeting pipeline step (candidate creation and
once-only processing), and a full end-to-end pipeline run against a temp vault. Test fixtures
are representative and invented — **no real messages**.

## Current limitations

- **Limited real-world testing.** It has been run against the author's own Microsoft 365
  tenant and Obsidian vault, but not across a range of tenant configurations, mailbox sizes,
  or Teams setups; behaviour may vary in other environments.
- **Outlook seeding** pulls a bounded lookback window then stores a "latest" delta link;
  very large mailboxes page up to a per-run cap. Teams uses per-chat/per-channel watermarks.
- **Finished-meeting review** depends on delegated transcript entitlement, which varies by
  tenant/meeting; transcripts can also take a few minutes to appear after a meeting ends.
  SharePoint **recording** links are read from the meeting chat's recording event — for
  **channel** meetings (whose recording event lives in the channel, not a meeting chat) the
  link may not surface yet, in which case the item falls back to the Outlook occurrence. The
  distiller can over-extract on long transcripts; second-pass classification filters most of
  it, but expect more meeting candidates than messages.
- The schema is created via `EnsureCreated()` (no EF migrations yet); changing entities means
  recreating the local DB.
- Reconciliation implements the deterministic tiers (source id, URL, conversation, title
  similarity). **Embedding/semantic similarity and LLM adjudication** for ambiguous matches
  are stubs for a future slice.
- The first-run experience is a sequential settings flow rather than a step-by-step wizard.
- Toast action buttons rely on the unpackaged Notifications activation; if activation can't be
  registered, the toast still shows and clicking opens the source.
- Stale-request thresholds vary by context and a priority-contact list; richer per-sender
  categorisation is future work.

## Contributing, security, and license

- Contributions are welcome — see [CONTRIBUTING.md](CONTRIBUTING.md).
- For security issues, follow [SECURITY.md](SECURITY.md) (please don't open a public issue).
- Third-party attributions are in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
- Licensed under the [MIT License](LICENSE).

All examples, sample vault content, and test fixtures use invented, neutral data — no real
messages, contacts, tenants, or workplace references.
