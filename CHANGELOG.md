# CarboRustem Changelog

Rust Carbon Event Monitor. Development history and release changes.

## v1.4.8 - 2026-12-30

- Re-named `player-wounds` to `player-downed` in the console command, status output and log filename to distinguish downed players from players receiving damage.
- Changed the event label from `WOUND` to `DOWNED`.
- Re-named the JSON configuration parameter LogPlayerWounds to LogPlayerDowned.
- The console status now uses the version declared in the plugin Info attribute, removing the need to update the version number in two places.
- Updated the README to reflect these changes.

## v1.4.5 - 2026-12-29

- Added monitoring of key lock and code lock placement on another player's wooden, sheet metal and armoured doors (single and double), and garage doors.
- Added the independent `door-lock-placement` setting, enabled by default, and the corresponding daily log file.
- Door lock records include the placing player, door owner, door type, coordinates, map grid, lock type and TC authorisation status where available.
- Added door lock logs to the existing ZIP archiving process. Locks placed on the owner's own doors, boxes, other containers, gates and hatches are excluded.
- Updated the README to reflect the new functionality.

## v1.4.3 - 2026-12-29

- First public release of CarboRustem on GitHub, under the MIT licence.
- Consolidated the tested event monitoring, configuration, optional monument filtering, Wipe Event scheduling and ZIP archiving functionality.
- Finalised the README, including installation, configuration, log files, archiving and troubleshooting.

## v0.4.3 - 2026-12-28

- Added the `monument-filter` setting to make filtering of player hits, wounds and kills optional.
- Disabled monument filtering by default so otherwise eligible PvP events are recorded regardless of location.
- Retained PvP records when native monument data is unavailable rather than discarding them.
- Documented the limitations of Rust's native monument boundaries.
- Code fixes during beta testing by Iana (Shikkoka).

## v0.3.2 - 2026-12-28

- Replaced the external compression process with native C# ZIP compression after encountering tar.gz creation and verification failures under RustDedicated.
- Added verification of archive contents against source files before removing original logs.
- Successfully tested ZIP archive creation, extraction, integrity and removal of the archived source log on SPEX.
- A draft release build used version v1.3.2 before the monument filtering changes were incorporated. It was superseded by v1.4.3.

## v0.3.1 - 2026-12-28

- Revised tar.gz archive creation and verification using maximum gzip compression.
- Investigated failures when invoking tar and gzip from C# despite successful shell execution.
- Source logs were retained when archive creation or verification failed.

## v0.3.0 - 2026-12-28

- Added configurable weekly, biweekly and monthly wipe schedules.
- Added optional automatic suspension of logging for the 24 hours preceding the configured wipe deadline via `wipe-event-auto`.
- Added automatic resumption of monitoring at the deadline, subject to the master switch, manual suspension and individual settings.
- Introduced wipe-based log archiving and configurable archive retention.

## v0.2.1 - 2026-12-28

- Added detection of key lock and code lock placement on another player's TC.
- Added the independent `tool-cupboard-lock-placement` setting and dedicated daily log file.
- Recorded both the TC owner and placing player, including TC authorisation status. Authorisation does not constitute ownership.

## v0.2.0 - 2026-12-28

- Implemented player hit, wound and kill monitoring, structural damage and destruction, and TC destruction.
- Added event records with timestamps, Steam IDs, positions, map grids and relevant damage details.
- Recorded observed TC lock state and attacker authorisation on TC destruction.
- Activated individual event switches, master control and manual Wipe Event suspension.
- Added buffered daily log writing and subscribed only to the hooks required by enabled monitoring categories.
- Initially restricted PvP logging to events outside Rust's native monument bounds.

## v0.1.0 - 2026-12-28

- Foundation build for the Carbon framework.
- Implemented JSON configuration, validation, admin-only console and RCON commands, log directories, timezone settings and timezone change logging.
- Verified command handling and configuration persistence on SPEX.
- Game-event monitoring, scheduled Wipe Events and archiving were not active in this build.

## v0.0.1 - 2026-12-27

- Initial proof of concept for CarboRustem, a non-intrusive server-side event monitoring and logging plug-in for RustDedicated using the Carbon framework.
