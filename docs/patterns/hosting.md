# Hosting on Azure Container Apps

How kingofwees.com runs is in `infra/README.md`. This page is why: the choices made in Slice 5 (`PLAN.md`), what they cost, what was rejected, and what went wrong along the way.

## The shape

One Azure Container Apps (ACA) app, **one replica, always warm**, at the smallest size (0.25 vCPU / 0.5 GiB), on the Consumption plan. Database: the **Azure DocumentDB free tier** (MongoDB API, 32 GB). Images on **GitHub Container Registry (GHCR)**, built and rolled out by `infra/deploy.sh` from Wallie's Mac. **Cloudflare** stays registrar and DNS, with records **DNS only**. Budget: under $25 a month, with an Azure budget alert at $25.

## Why

- **Always warm, not scale to zero.** Neighbors open the site when King turns up; a cold start costs them seconds at the one moment it matters. At the idle rate one small replica costs about $6 a month.
- **Exactly one replica.** The rate limits (`request-limits.md`) live in the process's memory, so a second replica would double every limit and nothing would fail. More replicas need the limits in a shared store first.
- **The smallest size held.** Measured before anything was created (Slice 5 step 1, image capped at 0.25 CPU / 512 MiB): a simulated neighborhood evening plus a "King's here" spike peaked at 7.7% of a core and 98 MiB with no errors; a 2,100-request stress burst peaked at 25% of a core and 89 MiB. About 5× memory headroom.
- **DocumentDB, not a Mongo container.** Mongo can't run on ACA: its network file shares corrupt Mongo's data directory. The free tier is effectively unlimited here — a year of entries at 4 a day dumps to 44 KB. The store contract tests passed against it (46/46) before go-live.
- **Our own deploy script, not `aspire deploy`.** Aspire's Container Apps environment adds an Azure Container Registry (about $5 a month), a Log Analytics workspace and the dashboard by default. GHCR is free for a public repository, and the image holds no secrets.
- **Cloudflare DNS only.** ACA's free managed certificate (DigiCert) is issued and renewed only while DigiCert reaches the app directly: an A record to the environment's IP for the apex, a CNAME straight to the app's address for `www`. Cloudflare's proxy breaks both. A CAA record, if one is ever added, must allow `digicert.com`.

## Rejected, with costs

| Option | Why not |
|---|---|
| One VM (B1ms) with Docker Compose | ~$22 a month, plus OS patching, a firewall and a certificate to look after. Kept as the fallback below. |
| Scale to zero on free tiers | ≈ $0, but cold starts. |
| Every container on ACA (Mongo and the dashboard too) | Always-on database and telemetry billed per second: the most expensive shape, and Mongo can't run there anyway. |
| Azure DNS | Domains on Cloudflare Registrar must keep Cloudflare's nameservers. |
| Azure Front Door | $35+ a month. |
| Let's Encrypt in Kestrel | Renewals become ours; LettuceEncrypt is archived. |

## Database connections

The Mongo client keeps **three connections open** (`MinConnectionPoolSize = 3`, `Program.cs`; 2026-12-11). The driver's default minimum is 0 and it drops a connection idle for ten minutes; the readiness probe's ping every 10 seconds keeps exactly one in use. Home asks for the status and the spots at once, so on a quiet site the second read opened a new connection — TLS, hello and SCRAM — on the visitor's request. Measured over 30 days of `AppDependencies` (2026-12-11): 175 of 778 page-data requests carried a `saslStart`; `GET /api/king/spots` 113 of 240, at p50 482 ms against 16 ms without, status 36 of 325 at 317 against 58 ms.

Benchmarked against a local `mongo:8.3` with driver 3.12.0 (a ping a second, then three reads at once after the idle time had passed): minimum 0 opened 2 new connections on the request path every round; minimum 3 opened none — once the driver's background upkeep had run, about a minute; 8 seconds after the connections expired it still opened 2. So a visit inside that minute can still pay. Not verified: that production's drops are the driver's idle time and not DocumentDB closing connections itself, and the free tier's connection limit (the app holds 3 plus the driver's monitoring connection). The check after a deploy: `saslStart` rows in `AppDependencies`, outside deploys, should all but stop.

## Telemetry

The app sends its traces, logs and own counters to Application Insights with the Azure Monitor exporter, stored in a Log Analytics workspace: the first 5 GB a month per billing account are free, and a 0.05 GB-a-day cap keeps the worst case to about $4 a month. Memory, CPU and restarts come from ACA's free platform metrics. At first the environment's managed OpenTelemetry agent did the sending (no code change, no compute charge), but it left every request's `ResultCode` 0 and `Success` true — `telemetry.md`.

Rejected: ACA's managed Aspire dashboard (preview, price not documented, telemetry in memory only — a restart loses it) and our own dashboard app (~$6 a month more, in memory only, needs its own sign-in).

Nothing personal is exported: the span scrubber and `TelemetryPrivacyTests` (spans and logs) guard that. After go-live every `client_IP` in Application Insights read `0.0.0.0`.

## Backups

Backups are ours rather than the free tier's (Microsoft's free-tier page, 2026-06-02, says backup and restore aren't supported, yet the cluster reports a `backup.earliestRestoreTime` — contradictory, checked 2026-10-24, so ours stay the backup of record), so a scheduled ACA job runs `mongodump` nightly in the stock `mongo:8.0` image (pinned by digest — no image of ours to build) and uploads with its own managed identity (no storage key). A backup counts only once restored: `infra/restore-drill.sh` restores into a throwaway local Mongo and checks every collection's count. The archives are the database's only other copy, so (2026-10-24, security review fix 6) the account keeps deleted or overwritten blobs for 30 days (soft delete and versioning — the job's identity can delete what it writes) and the cluster and both storage accounts carry a `CanNotDelete` lock: one `az` typo or a bad script edit can't remove them without an Owner first removing the lock. A metric alert on the job's failed executions emails Wallie, and since 2026-10-25 another when no execution succeeded in a day (the schedule off, the job stuck), and `backup.sh` fails its run unless the dump reports King's entries and a plausible size — a 0-document dump that "succeeded" was the one failure nothing would see (metric alerts and the emails are within Azure Monitor's free allowance).

Starting the job by hand with an override (an image, command, args, env or resources — the way the failed-backup alert was tested, `--command false`) needs `Microsoft.App/jobs/write` on the job as well as `jobs/start/action`: Microsoft announced the tightening on 2026-10-27 ([azure-container-apps issue 1872](https://github.com/microsoft/azure-container-apps/issues/1872)); an override start without it fails with `JobStartOverrideAuthorizationFailed`, and an empty `containers: []` counts as an override. Checked 2026-10-28: nothing here changes — the nightly run is a scheduled execution (unaffected), only Wallie's Owner account starts the job by hand (Owner includes `jobs/write`), no workflow or service principal can reach the job, and `az containerapp job start` with no override flags (az 2.90.0, read in `command_modules/containerapp/_clients.py`) POSTs no body at all. Revisit if a narrower identity ever starts the job: grant it both actions, or limit it to plain starts.

## What went wrong on the way

- **`/health` answered 200 with the database down** in the built image: the health endpoints were mapped only in Development, so the SPA fallback answered them. They're mapped in every environment now (`health-checks.md`).
- **Every request was a 500** with the portal's DocumentDB connection string: it names no database, so no `IMongoDatabase` was registered. Startup now refuses a connection string without one.
- **Every visitor would have shared one rate limit** behind ACA's ingress (`visitor-address.md`).
- **Failing mongo tools print the whole connection string, password included.** Every script passes the URI in a `--config` file and scrubs the tools' output.
- **Re-applying the app's definition could drop its custom domains**: `provision.sh` re-applies the whole definition on every run, so it carries the bound domains over.

## Fallback

If ACA or DocumentDB stop working out: one Azure VM running the app and Mongo with Docker Compose, Cloudflare's proxy in front with an origin certificate in Kestrel, port 443 open only to Cloudflare's address ranges. Restoring a backup into plain Mongo needs `--noOptionsRestore --noIndexRestore` (`infra/README.md` → "Restoring a backup").
