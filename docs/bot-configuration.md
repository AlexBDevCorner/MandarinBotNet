# Bot configuration

Bot behavior is bound from the `Bot` configuration section and validated when
the host starts. Production refuses to start when credentials are missing, no
job is enabled, an enabled league job lacks its league ID, a schedule is
invalid, or an enabled notification job has no explicit notification target. This prevents a
partially configured deployment from appearing healthy while doing the wrong
work.

The tracked `appsettings.json` contains only non-secret schedule defaults. All
jobs and command registration are disabled, and the notification target list is
empty. Welcome messages are also disabled. A checkout therefore cannot
broadcast or mutate Discord merely because someone supplies a token.

## Discord member intent

Welcome messages use Discord's guild-member join event. The application enables
Discord.NET's `GuildMembers` gateway intent in code, but Discord must also permit
the privileged intent for the bot application. In the Discord Developer Portal,
open **Applications > your application > Bot > Privileged Gateway Intents** and
enable **Server Members Intent** before enabling welcome messages. Without both
sides configured, Discord will not deliver member-join events.

## Discord chat

Chat is disabled by default. To try it in a test channel, enable **Message
Content Intent** under **Applications > your application > Bot > Privileged
Gateway Intents** in the Discord Developer Portal. Give the bot permission to
view the channel, read message history, send messages, and attach files for long FPL lists. Supply these values
through the runtime configuration and restart the bot:

```dotenv
Bot__Chat__Enabled=true
Bot__Chat__ChannelIds__0=<DISCORD-CHANNEL-ID>
Bot__Chat__OpenCodeGoApiKey=<OPENCODE-GO-API-KEY>
Bot__Chat__ReasoningEffort=Low
```

Create an API key in the [OpenCode Console](https://opencode.ai/console) for
the workspace with your Go subscription. DeepSeek V4.1 Flash requires the
workspace's **Settings > Privacy > Regions** setting to allow **Global**.
Keep **Extra Usage** off on the Go page if you want requests to stop at the
subscription limit. [OpenCode Go settings](https://opencode.ai/docs/console/go/)

Add more channels with `__1`, `__2`, and so on. In an enabled channel, mention
the bot, reply to it, or try
`Вот если бы бот мог сказать, стоит ли капитанить Бруно Фернандеша`. Standalone
messages use the author's own history in that channel. Anyone in the channel can
continue a shared conversation by replying directly to one of the bot's answers
in that chain. The first answer and its prompt start the shared history.

Candidate messages and up to 12 recent exchanges from the matching conversation
go to OpenCode Go, which serves DeepSeek V4.1 Flash for chat. Conversation
history expires 45 minutes after the last bot reply and clears when the bot restarts.
Let participants know before enabling chat in a shared channel.

If DeepSeek returns HTTP 503 or an inference rate limit, the bot switches to
GLM-5.3-Flash for that reply. The fallback uses the same Go key, prompt, and
research already gathered. A subsequent Discord message starts with DeepSeek
again. An explicit Go usage-limit error skips the fallback because the models
share the subscription allowance.

Before generating a reply, the bot sends Jev the latest message and the previous
question and answer, when available. It uses the same OpenCode Go key. Jev checks
for FPL and public affairs, including politics. DeepSeek receives the shared chat
prompt with the instructions for any applicable topics. A mixed question can use
both sets of instructions. If Jev is unsure or unavailable, the bot keeps the
relevant guidance available and continues to DeepSeek.

To add a mode, add an entry to `Modes` in
[`ChatPrompts.cs`](../DiscordBot/Chat/ChatPrompts.cs) with a unique key, a yes/no
question for Jev, and the instructions DeepSeek should use for that topic.

The bot can look up named players or query the full FPL list by club, position,
price and availability. It can show every match, including flagged players, and
attaches the full results when they exceed Discord's message limit. Player facts
include current price, availability, form, season points, minutes and starts.
Recent match minutes and points can be checked for individual players.

When chat is enabled, Quartz refreshes the player catalogue and fixtures on
startup and every 15 minutes. The snapshots are stored in
`data/fpl-chat-snapshots.db` and reused after a restart. Replies identify the
season and data timestamp. After 30 minutes the bot labels the catalogue as
last known and withholds current pick advice. You can override these defaults
with `Bot__Chat__FplRefreshInterval=00:15:00` and
`Bot__Chat__FplMaxDataAge=00:30:00`. The refresh interval must be positive
and no longer than the maximum data age.

Set `Bot__Chat__TavilyApiKey` in runtime configuration to enable public web
search. The bot sends focused search queries to Tavily and can cite the results
in Discord. A reply can combine FPL lookups with follow-up web searches. The
research phase runs for up to two minutes or 12 tool calls,
with time for a final answer using the evidence gathered. Tell participants
that public search queries may be sent to Tavily when enabling web search.
[Tavily Search documentation](https://docs.tavily.com/documentation/api-reference/endpoint/search)

Thinking defaults to `Low`. Set `Bot__Chat__ReasoningEffort` to `High` or `Max`
for more reasoning, or `None` to turn thinking off. Higher effort can use more
of your Go allowance and take longer to answer.

## Production environment

Supply secrets and deployment-specific identifiers through environment
variables or another configuration provider. A Docker env file enabling all
jobs for one target looks like this:

```dotenv
Bot__Discord__Token=<DISCORD-BOT-TOKEN>
Bot__Discord__ReadinessTimeout=00:00:30
Bot__Discord__Commands__RegistrationMode=Global
Bot__WelcomeMessages__Enabled=true
Bot__WelcomeMessages__GuildId=<WELCOME-GUILD-ID>
Bot__WelcomeMessages__ChannelId=<WELCOME-CHANNEL-ID>
Bot__FantasyPremierLeague__ClassicLeagueId=<CLASSIC-LEAGUE-ID>
Bot__FantasyPremierLeague__HeadToHeadLeagueId=<HEAD-TO-HEAD-LEAGUE-ID>
Bot__FantasyPremierLeague__MaxStandingsPages=10
Bot__FantasyPremierLeague__RecognitionRuleVersion=v1
Bot__FantasyPremierLeague__LargeBenchPointsThreshold=8
Bot__FantasyPremierLeague__CaptainSuccessEffectivePointsThreshold=20
Bot__FantasyPremierLeague__CaptainDisasterPointsThreshold=2
Bot__FantasyPremierLeague__CaptainDisasterViceCaptainPointsThreshold=8
Bot__FantasyPremierLeague__TransferCostAchievementThreshold=8
Bot__FantasyPremierLeague__LiveNotificationCooldownMinutes=60
Bot__FantasyPremierLeague__SignificantLiveRankChange=2
Bot__FantasyPremierLeague__AutomaticSubstitutionHighlightPoints=5
Bot__Schedules__TimeZoneId=Europe/Riga
Bot__Schedules__PremierLeagueNotifications__Enabled=true
Bot__Schedules__PremierLeagueNotifications__Cron=0 0/15 * * * ?
Bot__Schedules__UclFantasyNotifications__Enabled=true
Bot__Schedules__UclFantasyNotifications__Cron=0 0/15 * * * ?
Bot__Schedules__ClassicStandings__Enabled=true
Bot__Schedules__ClassicStandings__Cron=0 0 17 * * ?
Bot__Schedules__HeadToHeadStandings__Enabled=true
Bot__Schedules__HeadToHeadStandings__Cron=0 0 17 * * ?
Bot__Schedules__BenchWarmingLeague__Enabled=true
Bot__Schedules__BenchWarmingLeague__Cron=0 0 18 * * ?
Bot__Schedules__FplStatisticsCollection__Enabled=true
Bot__Schedules__FplStatisticsCollection__Cron=0 0 19 * * ?
Bot__Schedules__FplGameweekRecap__Enabled=true
Bot__Schedules__FplGameweekRecap__Cron=0 0 20 * * ?
Bot__Schedules__FplLiveInsights__Enabled=true
Bot__Schedules__FplLiveInsights__Cron=0 0/15 * * * ?
Bot__Schedules__FplPriceChanges__Enabled=true
Bot__Schedules__FplPriceChanges__Cron=0 0 12-22 * * ?
Bot__Schedules__FplChipWatch__Enabled=true
Bot__Schedules__FplChipWatch__Cron=0 0 6,12,18 * * ?
Bot__UclFantasy__LeagueId=25247707
Bot__Schedules__UclStandings__Enabled=true
Bot__Schedules__UclStandings__Cron=0 0/15 * * * ?
Bot__FantasyPremierLeague__ChipWatch__MinimumNotificationScore=60
Bot__FantasyPremierLeague__ChipWatch__NotificationWindowStartHours=36
Bot__FantasyPremierLeague__ChipWatch__NotificationWindowEndHours=18
Bot__Notifications__Targets__0__GuildId=<FIRST-GUILD-ID>
Bot__Notifications__Targets__0__ChannelId=<FIRST-CHANNEL-ID>
Bot__Notifications__Targets__0__MentionEveryone=false
```

## AutonomousWork dispatcher trigger

The optional `AutonomousWorkDispatcher` uses the existing Quartz scheduler as a
reliable clock for AutonomousWork. When enabled, a Quartz job fires every 10
minutes and sends one GitHub workflow-dispatch request for
`AlexBDevCorner/AutonomousWork/.github/workflows/dispatch.yml` on `master`.
Task selection, claiming, reconciliation, retries, review handling, and
target-repository dispatch remain owned by AutonomousWork. The trigger never
inspects tasks and does not depend on Discord connectivity.

Tracked `appsettings.json` keeps the trigger disabled with safe defaults:

```json
"AutonomousWorkDispatcher": {
  "Enabled": false,
  "Cron": "0 0/10 * * * ?",
  "Owner": "AlexBDevCorner",
  "Repository": "AutonomousWork",
  "Workflow": "dispatch.yml",
  "Ref": "master"
}
```

No token is committed. To enable, configure the non-secret values and supply
the token only through the runtime secret provider:

```dotenv
Bot__AutonomousWorkDispatcher__Enabled=true
Bot__AutonomousWorkDispatcher__Cron=0 0/10 * * * ?
Bot__AutonomousWorkDispatcher__Owner=AlexBDevCorner
Bot__AutonomousWorkDispatcher__Repository=AutonomousWork
Bot__AutonomousWorkDispatcher__Workflow=dispatch.yml
Bot__AutonomousWorkDispatcher__Ref=master
Bot__AutonomousWorkDispatcher__Token=<AUTONOMOUSWORK-DISPATCH-TOKEN>
```

The token is a fine-grained token scoped only to the private
`AlexBDevCorner/AutonomousWork` repository with the minimum permission required
to create a workflow dispatch event. Startup validation requires a valid Quartz
cron always, and requires owner, repository, workflow, ref, and token when
enabled. A disabled configuration does not require a token. A failed GitHub
request is logged without the token, fails that Quartz execution, and leaves
future 10-minute occurrences unchanged; there is no fast retry loop.

Deadline notification jobs run every 15 minutes by default. This provides four
delivery attempts during the final 70-minute reminder window if an upstream API,
Discord, or the application is briefly unavailable. Delivery checkpoints still
ensure that each reminder is published only once per event and target. Existing
deployments with hourly `PremierLeagueNotifications` or `UclFantasyNotifications`
cron overrides must remove those overrides or change them to `0 0/15 * * * ?`.

Keep `Bot__Discord__Token` only in the VM env file or the deployment platform's
secret provider. Never put it in `appsettings.json`, source control, logs, or a
container image.

`Bot__WelcomeMessages__Enabled` is an explicit opt-in. When enabled, only joins
in `Bot__WelcomeMessages__GuildId` are handled, and the welcome text plus the
packaged `pc7n1.jpg` image are sent together to
`Bot__WelcomeMessages__ChannelId`. Missing or unavailable destination settings
are logged and skipped without disconnecting the bot. The message includes a
short onboarding checklist, the three league join links, and `/help` for the
full command guide.

Application-command registration publishes `/help`, `/prices`, `/deadline`,
`/live`, `/standings`, `/uclstandings`, `/profile`, `/achievements`, `/benchleague`, `/chips`, `/chipwatch`,
`/eventwatch`, and `/hugme`. `/deadline` includes exact Riga civil time for both FPL and UCL
plus a Discord relative timestamp that keeps counting down in the client.
`/eventwatch` exposes the `status` and `test` subcommands for EventWatch
diagnostics.

`MaxStandingsPages` bounds the number of FPL standings pages fetched by each
job. The default of 10 represents up to 500 league entries while preventing a
bad or unexpectedly large upstream pagination sequence from running forever.

## Historical FPL statistics

The `FplStatisticsCollection` job is disabled by default. When enabled, it
records the latest completed gameweek, if it is not already stored, from the
configured classic league into `data/fpl-statistics.db`. Each snapshot is
keyed by season and gameweek and includes manager standings, rank changes,
lineup picks, captaincy, live player points, bench points, transfer-hit costs,
deadlines, and capture metadata. Older gameweeks are not backfilled because the current FPL
standings endpoint returns the current table; collection starts with the
latest completed gameweek available after the feature is enabled. The
collection job does not publish a Discord message and therefore does not
require a notification target. A failed write is logged and rolled back so a
partial snapshot is never exposed to later features.

## FPL gameweek recap

The `FplGameweekRecap` job is disabled by default. When enabled, it makes sure
the latest completed gameweek has a complete historical snapshot, calculates
the winner, score range, average, rank movement, and deterministic awards, then
publishes the recap to every notification target. It can run after the separate
`FplStatisticsCollection` job or collect the missing snapshot itself. Recaps are
checkpointed by season, gameweek, guild, and channel, so retries do not publish
the same target twice. Ties are ordered by current rank, team name, and entry ID;
only the five largest rank movements are listed. Incomplete or unavailable source
data is logged and skipped rather than turned into a misleading message.

Each completed gameweek also evaluates the configured achievement rules and persists
the resulting awards and manager ratings in `data/fpl-recognition.db`. Awards are
keyed by league, season, manager, achievement, and occurrence. Repeatable awards
can occur once per gameweek, while one-time awards are retained for the season and
are not duplicated when the recap job is retried. The first completed recognition
evaluation is also marked for each league, season, and gameweek, so retries return
the persisted result—including an empty award set—instead of applying newer rules
to an already recorded gameweek. Ratings and awards are therefore immutable after
their first write.

The initial rule set is:

- **First Blood** is a one-time award for each manager tied for the highest score in
  the first recorded gameweek of a season.
- **Bench Warmer** is repeatable when a manager leaves at least
  `LargeBenchPointsThreshold` points on the bench.
- **Captain Disaster** is repeatable when the captain scores at most
  `CaptainDisasterPointsThreshold` raw points and the vice-captain scores at least
  `CaptainDisasterViceCaptainPointsThreshold` raw points.
- **Differential Merchant** is repeatable when only one manager in the configured
  league captains that player in the gameweek.
- **-8 Enjoyer** is repeatable when the FPL entry history reports at least
  `TransferCostAchievementThreshold` points in transfer hits.

The Fraud Rating is a deterministic 0-100 score calculated from bench points,
captain versus vice-captain failure gap, transfer-hit cost, and rank falls. Its
component weights are 40, 30, 20, and 10 points respectively, with caps of 10 bench
points, a 10-point captain gap, an 8-point transfer cost, and a five-place rank fall.
The Maguire Index is a deliberately opaque but deterministic 0-100 modulo score
seeded by the league snapshot's entry, event, total score, bench points, transfer
cost, and captaincy points. Both results and their `RecognitionRuleVersion` are
stored so changing thresholds or formulas affects future records without rewriting
historical awards or ratings. The recap publishes the current gameweek's persisted
achievements and ratings.

## Bench warming league

The bench warming league is an alternative standings table tracking fantasy
points league managers leave on the bench. Once a gameweek finishes, the
`BenchWarmingLeague` job fetches every classic-league entry's final lineup,
sums the points of players who stayed benched (multiplier `0` after automatic
substitutions), and persists per-round results into a separate SQLite database
(`data/bench-warming-league.db` next to the notification database). Standings
accumulate per manager across the season and reset naturally when a new FPL
season starts because every row is keyed by the season name.

The job requires `Bot:FantasyPremierLeague:ClassicLeagueId` and posts a round
summary to every notification target after calculating a new round. The
`/benchleague` slash command shows the current season standings on demand.
Historical rounds are not backfilled; tracking starts when the feature ships.

## Live FPL insights

The `/live` slash command calculates the current gameweek view for every entry in
the configured classic league. It combines the active gameweek, current standings,
entry picks, and live player data to show live points and players remaining to play.
The message includes all managers meeting the configured bench threshold, captain
disasters, captain successes, and automatic-substitution salvations. Ties are not
discarded.

The classic league standings `last_updated_data` timestamp is retained as standings
metadata only and never blocks the live calculation. The `/live` command keeps
fetching fixtures, event live data, and manager picks even when the standings
snapshot is old; it only reports failure when the required FPL responses fail or fail
validation. The FPL HTTP client already classifies rate limits and transient upstream
failures for retry; the live service turns an exhausted failure into a safe command
response and skips the scheduled publication.

The optional `FplLiveInsights` job is disabled by default. When enabled, it polls at
the configured cron interval. The default `0 0/15 * * * ?` schedule gives it four
observations per hour. Polling frequency and publication frequency are separate.
The first observation of each gameweek establishes a baseline and sends nothing.
Later observations compare the current state with the immediately preceding state.

The scheduled job creates highlights only when the league leader changes, a manager
moves by the configured number of places, a bench or captain-success threshold is
crossed, a captain disaster becomes final, or an automatic substitution saves enough
points. It stores the observed snapshot, pending highlights, digest sequence, and
per-target cooldown in `data/fpl-live.db`. Restarting the bot therefore does not reset
the cooldown or replay acknowledged highlights.

A leader highlight requires one unique leader to be replaced by another unique
leader. Transitions into or out of a tie for first stay silent. The reported lead is
the score difference from the highest strictly lower score group, so several managers
can share second place.

The first meaningful change after the baseline can publish on the next scheduler
execution. A successful publication starts the per-target cooldown. Highlights found
during that cooldown are merged into one short digest. Repeated bench, captain, rank,
and leader changes replace the pending value instead of adding duplicate lines. A
failed Discord send leaves the digest pending and does not start the cooldown. At the
default settings, each target receives at most one successful live digest in any
rolling 60-minute period.

Removing a Discord target from configuration stops new highlights and publications
for that target, but keeps its publication sequence and pending state in SQLite. If
the target is added again during the same gameweek, its next digest continues with a
new source identifier instead of colliding with an earlier delivery checkpoint.

Routine score changes do not create highlights by themselves. Fixture start and end,
`Playing` or `YetToPlay` count changes, rank movement below the configured threshold,
standings metadata, and changing swing insights also remain silent. With the default
threshold, a one-place move stays silent.

The `/live` slash command is independent of this state. It always calculates and
returns the complete current dashboard with no cooldown and no dependency on prior
notifications. Configure the live thresholds explicitly when changing the defaults:

- `LargeBenchPointsThreshold` is the total raw points left on a manager's bench.
- `CaptainSuccessEffectivePointsThreshold` is the captain's multiplied points.
- `CaptainDisasterPointsThreshold` is the maximum raw captain points for a disaster.
- `CaptainDisasterViceCaptainPointsThreshold` is the minimum raw vice-captain points
  required for the same alert.
- `LiveNotificationCooldownMinutes` is the successful-publication cooldown for each
  Discord target. The default is `60`.
- `SignificantLiveRankChange` is the minimum movement between observations. The
  default is `2` places.
- `AutomaticSubstitutionHighlightPoints` is the minimum saved-points value for an
  automatic-substitution highlight. The default is `5`.

## FPL player price changes

The optional `FplPriceChanges` job is disabled by default. When enabled, it checks
the current price of every FPL player at the top of each hour from 12:00 through
22:00 in `Europe/Riga`. It stores the latest successful snapshot in
`data/fpl-price-snapshot.db` and publishes every detected player price change
since the previous notification. For the configured classic league, the job
loads the current public squad for each manager, annotates players owned in the
league with their owners, and totals the value change per team. League totals
and per-team impacts are based only on players actually owned by those teams,
while unowned players remain visible so managers can spot market opportunities.
Squad lookups run at most five at a time to avoid an API request burst in large
leagues. If none of the changed players are owned in the league, all market
changes are still listed with a note that league squads were not affected. If
only some squads load, the message reports its coverage; if league data is
unavailable, it falls back to the global changes instead of losing the
notification. The first run establishes the baseline and does not publish a
message.

The last successfully published change batch is stored alongside the current
price baseline. `/prices` checks for newer changes without advancing that
baseline, then shows either the new batch or the last published batch with
ownership from that batch's gameweek. This keeps the command useful between
scheduled checks and does not consume a change before the scheduled notification
can publish it.

## FPL Chip Watch

The optional `FplChipWatch` job is disabled by default. When enabled, it analyses the configured classic league's managers for chip availability and Free Hit opportunities. It uses the public FPL entry history (`/api/entry/{id}/history/`), the latest publicly visible squad (`/api/entry/{id}/event/{id}/picks/`), bootstrap-static, classic standings, and target-GW fixtures. No authenticated FPL session, external prediction API, or AI service is used; all calculations are deterministic.

- **Chip sets**: first half (GW1–19) and second half (GW20–end). An unused chip from the first half expires after GW19. Final GW is derived from bootstrap-static.
- **Restrictions**: Wildcard and Free Hit cannot be used in GW1; Free Hit cannot be used in consecutive Gameweeks (e.g., used in GW19 → not available in GW20, next available GW21).
- **Expiry urgency**: GW17 Low, GW18 High, GW19 Critical for first half; `final-2` Low, `final-1` High, `final` Critical for second half. Only High/Critical trigger scheduled notifications; Low is shown interactively.
- **Free Hit scoring** (0–100, deterministic): blanks dominate (+12 first 3, +8 additional, cap 60), unavailable non-blank +8 (cap 24), doubtful non-blank +4 (cap 12), difficult fixtures (all fixtures difficulty ≥4) +3 (cap 15). If `blank < 3`, score is capped at 59 so ordinary difficult fixtures cannot create a strong recommendation.
- **Levels**: 0–39 None, 40–59 Consider, 60–74 Strong, 75–100 VeryStrong. Only Strong/VeryStrong qualify for scheduled alerts.
- **Squad source**: the newest event before the target whose deadline has already passed (derived from `bootstrap.Events` and `TimeProvider`), never `target-1` blindly. For GW1 no previous public squad exists and only chip expiry is shown. User-facing output explicitly states the source GW and warns that transfers for the upcoming GW are not visible before the deadline.
- **Scheduled digest**: configurable window `Bot:FantasyPremierLeague:ChipWatch:NotificationWindowStartHours` (default 36) to `NotificationWindowEndHours` (default 18) before the deadline, polling at `Bot:Schedules:FplChipWatch:Cron` (default `0 0 6,12,18 * * ?` in `Europe/Riga`). No message is sent when there are no Strong/VeryStrong Free Hit signals or High/Critical expiry warnings. At most one digest per Discord target per Gameweek is sent via the existing notification checkpoint store (`fpl-chip-watch` type, identifier `fpl-chip-watch-gw-{id}`); failed targets can be retried without duplicating successful ones. Chip Watch never uses `@everyone`, even when `MentionEveryone=true`.
- **Commands**: `/chipwatch` shows league overview; `/chipwatch team:<name>` shows manager details with exact/unique partial matching (team name, manager name) and sanitized external names. `/chips` remains the static guide.

Key environment variables:

```dotenv
Bot__Schedules__FplChipWatch__Enabled=false
Bot__Schedules__FplChipWatch__Cron=0 0 6,12,18 * * ?
Bot__FantasyPremierLeague__ChipWatch__MinimumNotificationScore=60
Bot__FantasyPremierLeague__ChipWatch__NotificationWindowStartHours=36
Bot__FantasyPremierLeague__ChipWatch__NotificationWindowEndHours=18
```

Smart scoring in v1 covers Free Hit only; Bench Boost, Triple Captain and Wildcard expiry is tracked but their recommendation models are future work. All external FPL names are sanitized with `DiscordTextSafety.SanitizeExternalName`, and messages respect Discord's 2,000-character limit with bounded concurrency (5) for manager data.

## UCL Fantasy league standings

`/uclstandings` shows the current UCL Fantasy classic league table on demand.
It always fetches the latest data, renders league name/ID, ranks, team names,
total and matchday points, plus movement arrows when the feed provides a
previous rank. Large leagues are split into pages of 10 teams with
`/uclstandings page:<n>`; a single page never exceeds Discord's 2,000-character
limit and the footer reports `Страница X из Y • Всего N` so nothing is silently
truncated. Manual requests never touch the scheduled notification baseline.

The optional `UclStandings` Quartz job polls the same league about every
15 minutes in `Europe/Riga` and posts only after a meaningful change. It is
disabled by default.

```dotenv
Bot__UclFantasy__LeagueId=25247707
Bot__UclFantasy__MaxStandingsPages=10
Bot__UclFantasy__PageSize=25
Bot__UclFantasy__OptType=1
Bot__UclFantasy__PhaseId=1
Bot__UclFantasy__MatchdayId=0
Bot__Schedules__UclStandings__Enabled=false
Bot__Schedules__UclStandings__Cron=0 0/15 * * * ?
```

- **Anonymous endpoint assumption.** The client uses the observed anonymously
  accessible leaderboard
  `services/api/Leagues/{leagueId}/leagueleaderboard?optType=…&phaseId=…&matchdayId=…&vPageChunk=…&vPageNo=…&vPageOneChunk=…&leagueID=…`
  without Google/UEFA sign-in, cookies, or browser automation. The `buster`
  cache-buster is intentionally omitted. This is an observed behavior, not a
  documented guarantee; UEFA may restrict automated access in its terms, so the
  job stays moderate (25 entries per request, at most 10 pages ≈ 250 members
  by default and at most 20 pages ≈ 1,000 members when configured to the
  maximum, every 15 minutes) and never bypasses access controls.
- **Current matchday handling.** `phaseId`/`optType` default to the observed
  value `1` but remain configurable. `MatchdayId=0` (default) auto-detects the
  current matchday from the public fixtures feed (`mdIsCurrent`, falling back
  to the highest matchday with a warning); set a positive `MatchdayId` to pin
  an override. Matchday 1 is never hard-coded as current forever.
- **Complete-table guarantee.** All pages are followed using total/page
  information where available. A partial, inconsistent (league/phase/matchday
  or total mismatch across pages), empty, malformed, unauthorized, or
  rate-limited fetch throws `UclFantasyApiException` and never replaces the
  good baseline or produces a partial post.
- **Change-only notifications.** Each poll computes a deterministic SHA-256
  semantic snapshot of league/phase/matchday identity plus every member's
  stable ID, team/manager names, rank, last rank, total and matchday points.
  Timestamps, `buster`, response ordering, and message wording are ignored. The
  first valid poll per Discord target records a silent baseline
  (`SkippedInitialBaseline`) without an unsolicited post. Later polls send one
  `ucl-standings` message per target only when the snapshot differs; an
  unchanged top three does not excuse changes elsewhere, and A → B → A counts
  as two genuine changes. Baselines advance only after successful delivery, so
  a failed target retries while delivered targets stay silent. No `@everyone`
  ping is sent for this type. Outcomes are logged as `SkippedUnchangedStandings`,
  `SkippedInitialBaseline`, `SkippedSourceUnavailable`, `Completed`, or
  `CompletedWithDeliveryFailures`.
- **Query mapping and pagination.** `vPageChunk`/`vPageOneChunk` carry
  `PageSize` (default 25, max 50); `MaxStandingsPages`
  (default 10, max 20) bounds requests; a full last page at the bound is treated as
  incomplete rather than complete. `/uclstandings page:<n>` accepts pages 1–100,
  which covers every supported fetch bound (20 × 50 / 10 display rows = 100
  pages, including 11 × 50 = 550 members → 55 pages). Transport JSON accepts `leaderboard`,
  `entries`, `results`, `standings`, `members`, `teams`, and `rows` arrays plus
  common `entryId`/`teamName`/`rank`/`total` aliases, so a future UEFA rename is
  diagnosable from focused tests and fixtures instead of silently truncating.

## EventWatch (Riga FC ticket monitoring)

The optional `EventWatch` capability watches the actual Riga FC ticket
catalogue every 10 minutes and sends one Discord alert per watch when a
ticket for its opponent appears. It is a separate domain from FPL/UCL
(`DiscordBot.EventWatch`) and reuses the existing
`IDiscordNotificationPublisher` checkpoints, so no new database table is
required.

The public ticket landing page is `https://rigafc.lv/biletes/`, and the
authoritative catalogue is `https://shop.rigafc.lv/tickets`. The shop page
renders its products through a JavaScript ticket widget, so the bot reads
the stable HTTP JSON source exposing those same products (Biļešu Serviss
events for the Riga FC promoter) instead of driving a browser. Homepage,
calendar, and news pages are not EventWatch sources.

Tracked `appsettings.json` keeps the feature disabled with safe defaults and
no real Discord IDs:

```json
"Schedules": {
  "EventWatch": {
    "Enabled": false,
    "Cron": "0 0/10 * * * ?"
  }
},
"EventWatch": {
  "Watches": [
    {
      "Enabled": false,
      "Id": "riga-fc-atalanta-2026",
      "Title": "Riga FC vs Atalanta tickets",
      "MatchTerms": [ "Atalanta" ],
      "Targets": [
        {
          "GuildId": 0,
          "ChannelId": 0,
          "MentionEveryone": true
        }
      ]
    },
    {
      "Enabled": false,
      "Id": "riga-fc-smoke-kairat-2026",
      "Title": "Riga FC vs Kairat tickets",
      "MatchTerms": [ "Kairat" ],
      "Targets": [
        {
          "GuildId": 0,
          "ChannelId": 0,
          "MentionEveryone": false
        }
      ]
    }
  ]
}
```

A watch notifies only when a catalogue ticket/product itself names its
configured opponent (for example a product titled `Riga FC vs Kairat` for
the Kairat watch, or `Riga FC vs Atalanta` for the Atalanta watch). Matching
is scoped to the individual product entry, never to whole-page text. A
generic multi-match package such as the UEFA Conference League three-home-
match offer does not count as an individual Kairat or Atalanta ticket, and
neither does a calendar fixture with a generic `Tickets` button, a news
article, or a site-wide ticket link. Calendar `Tickets` buttons are
intentionally ignored because they can point at package offers rather than
individual match tickets. While the catalogue has no product for the
configured opponent, the bot stays silent. When the product first appears,
each watch sends exactly one `event-watch-ticket-available` notification per
configured target; repeats are suppressed by the existing notification
checkpoints.

Kairat (`riga-fc-smoke-kairat-2026`) is the early real-world validation
watch: it proves the exact production catalogue path Atalanta relies on,
because the Kairat match happens first. Atalanta (`riga-fc-atalanta-2026`)
is the later target watch. The two watches use independent watch/checkpoint
identities, so a Kairat notification can never suppress the later Atalanta
notification.

Each watch owns its dedicated Discord targets. EventWatch never publishes to
the general `Bot:Notifications:Targets` list, so the ticket alert can use a
different channel from normal bot notifications. `MentionEveryone` is
configured independently per EventWatch target and is permitted for the
`event-watch-ticket-available` type (the two legacy `event-watch-*` types
remain permitted for previously recorded checkpoints).

To enable in deployment, set the schedule plus the watch and its dedicated
target (real IDs belong only in runtime configuration):

```dotenv
Bot__Schedules__EventWatch__Enabled=true
Bot__Schedules__EventWatch__Cron=0 0/10 * * * ?
Bot__EventWatch__Watches__0__Enabled=true
Bot__EventWatch__Watches__0__Id=riga-fc-atalanta-2026
Bot__EventWatch__Watches__0__Title=Riga FC vs Atalanta tickets
Bot__EventWatch__Watches__0__MatchTerms__0=Atalanta
Bot__EventWatch__Watches__0__Targets__0__GuildId=<EVENTWATCH-GUILD-ID>
Bot__EventWatch__Watches__0__Targets__0__ChannelId=<EVENTWATCH-CHANNEL-ID>
Bot__EventWatch__Watches__0__Targets__0__MentionEveryone=true
```

Disabling `Bot__Schedules__EventWatch__Enabled` removes the scheduled
EventWatch job on the next process start and leaves all other jobs unchanged.
Do not poll Biļešu Serviss directly for purchases; the detection path reads
the catalogue product list, and the detected per-product ticket URL is
included in the Discord message.

### EventWatch verification procedure

Use this sequence to prove the production ticket monitoring works:

1. configure the real EventWatch target (index `0`, `riga-fc-atalanta-2026`)
   with its dedicated guild/channel IDs;
2. run `/eventwatch test` and verify the expected Discord channel receives the
   clearly labelled test message (no everyone mention, repeatable, no
   checkpoints consumed);
3. run `/eventwatch status` and verify the ticket catalogue is reachable and
   parsed, including product counts and any currently detected per-watch
   matches with evidence links;
4. configure and enable the Kairat validation watch (index `1`,
   `riga-fc-smoke-kairat-2026`) with its dedicated target;
5. while no individual Kairat product exists, status should report
   healthy/no match and Discord should remain silent;
6. when an individual Kairat product appears in the real catalogue, the
   normal scheduled job should send one Kairat notification through the
   normal catalogue → detector → job → publisher → Discord → checkpoint path;
7. keep the Atalanta watch (`riga-fc-atalanta-2026`) independently configured
   for later detection.

> ⚠️ Never repurpose `riga-fc-atalanta-2026` with test match terms. Its
> `event-watch-ticket-available` checkpoints are keyed by
> `event-watch:riga-fc-atalanta-2026`; a test delivery under that identity
> would consume the real notification and suppress the future Atalanta alert.

`/eventwatch status` uses the real production catalogue fetch/detector path
and reports scheduling state, enabled watch IDs/titles, the ticket catalogue
source, product counts, per-watch match terms and detected matches with
evidence URLs, and a clear healthy/no-match versus catalogue-failure result.
It never publishes alerts and never marks checkpoints delivered.
`/eventwatch test` resolves the real configured EventWatch targets and sends
through the real Discord destination path with an everyone mention explicitly
disabled, so it is safe to rerun and can never consume the production
Kairat/Atalanta checkpoints.

### Kairat validation watch

Tracked configuration ships a second, disabled-by-default watch for early
real-world validation:

```json
{
  "Enabled": false,
  "Id": "riga-fc-smoke-kairat-2026",
  "Title": "Riga FC vs Kairat tickets",
  "MatchTerms": [ "Kairat" ],
  "Targets": [
    {
      "GuildId": 0,
      "ChannelId": 0,
      "MentionEveryone": false
    }
  ]
}
```

The Kairat watch uses the normal scheduled EventWatch path with
`MentionEveryone=false` and a watch ID different from
`riga-fc-atalanta-2026`, so its checkpoints
(`event-watch:riga-fc-smoke-kairat-2026`) are fully isolated from the
production Atalanta checkpoints. A checkout therefore cannot unexpectedly
publish test messages. To enable it, set:

```dotenv
Bot__EventWatch__Watches__1__Enabled=true
Bot__EventWatch__Watches__1__Id=riga-fc-smoke-kairat-2026
Bot__EventWatch__Watches__1__Title=Riga FC vs Kairat tickets
Bot__EventWatch__Watches__1__MatchTerms__0=Kairat
Bot__EventWatch__Watches__1__Targets__0__GuildId=<KAIRAT-GUILD-ID>
Bot__EventWatch__Watches__1__Targets__0__ChannelId=<KAIRAT-CHANNEL-ID>
Bot__EventWatch__Watches__1__Targets__0__MentionEveryone=false
```

It stays silent while the catalogue has no individual Kairat ticket and
sends exactly one notification when that product first appears. Disable it
(`...__1__Enabled=false`) once its validation purpose is served, or keep it
enabled until Kairat tickets appear; do not point it at unrelated events.

## Multiple targets and mentions

Targets are addressed only by Discord snowflake IDs. Add another independently
configured target by incrementing the array index:

```dotenv
Bot__Notifications__Targets__1__GuildId=<SECOND-GUILD-ID>
Bot__Notifications__Targets__1__ChannelId=<SECOND-CHANNEL-ID>
Bot__Notifications__Targets__1__MentionEveryone=true
```

`MentionEveryone` defaults to `false` for every target. Set it to `true` only
where broadcasts are intentional and the bot has permission to mention
everyone. When enabled, the `@everyone` mention is added **only** for
notification types that are explicitly permitted to broadcast. Currently the
permitted types are the FPL and UCL 24-hour and 1-hour deadline reminders
(`fpl-deadline-*` and `ucl-deadline-*`) plus the EventWatch ticket alert
(`event-watch-ticket-available`, alongside the legacy `event-watch-*`
types); all other
notification types are sent without a mention. Jobs never enumerate all
guilds and never fall back to channel display names. EventWatch targets are
configured per watch under `Bot:EventWatch:Watches`, not under
`Bot:Notifications:Targets`.
