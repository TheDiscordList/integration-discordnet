# Changelog

## Unreleased

## 0.2.2

- The `post.published`, `bot.incident_opened`, `bot.incident_updated` and
  `bot.incident_resolved` webhook events: `TdlPostPublished`, `TdlBotIncident` and
  their names on `TdlWebhookEvents`.
- A `Stats.Interval` below `MinGap` no longer spins on an unchanged count, and one
  too long for a timer no longer ends the stats posts.
- An exception while a run reads the client no longer ends that publisher: it runs
  again a minute later.
- A failed application id lookup is retried every minute instead of leaving the
  bot without posts until the next `Ready`.
- A `429` waits for its `Retry-After`. `X-RateLimit-Reset` only counts without
  one, so a host clock that runs behind no longer stretches the wait.
- A redirect from `BaseUrl` counts as a failure. It was followed as a `GET`, so a
  page that answered `200` was reported as posted.
- A stats token with whitespace or non-ASCII characters inside is refused with one
  warning instead of failing on every post.
- A `Cluster` whose id is not between 0 and its count minus 1 leaves heartbeats off
  with `cluster-count-unknown` instead of sending beats the API rejects.

## 0.2.1

- A shard reads `disconnected` only once Discord.Net has stopped reconnecting it.
  An unstarted or reconnecting shard reads `connecting`, so a routine reconnect or
  a sharded boot no longer opens a public incident.
- A shard's `guilds` is left out until that shard is ready, so a restart's first
  beat can no longer zero the public server count.
- The commands post comes back 5 minutes after a server error, a rate limit, a
  plan suspension or a failed fetch from Discord, until it lands or a terminal
  `4xx` ends it.
- A `PostCommandsAsync` that lands ends a pending retry, which would only post the
  same list again.
- A scheduled post that gets a `429` retries once the window lifts, if that lands
  before its next tick. A manual post still returns `throttled` at once.
- A heartbeat `429` no longer suspends stats and commands.
- `client.LogoutAsync()` pauses the publishers; the next `Ready` starts them again.
- A burst of shard transitions can no longer postpone the heartbeat.
- The release workflow refuses a tag that is not on `main` or does not match the
  csproj version.
- CI and release run on `actions/checkout` v7 and `actions/setup-dotnet` v6,
  referenced by version tag. Dependabot keeps them current.
- Tests run against Discord.Net 3.20.2, Microsoft.NET.Test.Sdk 18.11.0,
  xunit.runner.visualstudio 4.0.1 and Microsoft.Extensions.TimeProvider.Testing
  10.11.0. The package's own dependencies are unchanged.

## 0.2.0

- `TdlWebhook.Verify` throws `ArgumentException` on an empty or blank secret
  instead of checking signatures against an empty key. `examples/BasicBot`
  maps its webhook route only when `TDL_WEBHOOK_SECRET` is set.
- The `listing.bump_ready` webhook event: `TdlWebhookEvents.ListingBumpReady`
  and `TdlListingBumpReady`.
- Out-of-band heartbeats after a shard transition wait at least 10 seconds
  after the previous beat.
- Only network errors, timeouts, `408`, `425` and `5xx` are retried, and never
  past the next scheduled post. Any other `4xx` is reported once.
- A `429` suspension is capped at one hour, and every suspension and gap runs
  on a monotonic clock, so a wall-clock jump no longer stretches or cuts it.
- A pasted `Bearer ` prefix on the stats token is stripped, and the starting
  heartbeat interval is clamped to 15-60 seconds.

## 0.1.0 - 2026-10-15

- First release: `AddTheDiscordList` / `TdlAutoposter` for `DiscordSocketClient` and
  `DiscordShardedClient`, publishing server count, cluster heartbeats and global
  application commands to TheDiscordList.
- `TdlWebhook.Verify` for inbound webhook signatures, with typed event data.
