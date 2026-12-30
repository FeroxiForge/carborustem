# CarboRustem
Carbon Rust Event Monitor. A lightweight, configurable, non-intrusive event logging Carbon plugin for RustDedicated servers.

CarboRustem monitors and records combat between players, damage to other players' structures, and the placement of locks on other players' unlocked tool cupboards (TCs) and all wooden, sheet metal, armored, garage, doors. It does not alter any game mechanics or attributes, modify server settings, or interfere with gameplay whatsoever. The created logs are for server owners and admins to easily access and review.

Created by [Feroxi Forge](https://rust.penthux.net), for additional monitoring and logging purposes on public Rust servers, it is now shared with the wider Rust server owner/admin community.

*Note: [Rust](https://rust.facepunch.com/) is a hardcore multiplayer survival game by [Facepunch Studios](https://facepunch.com/). **NOT** to be confused with the Rust programming language.*

## Contents

- [Features](#features)
- [Files](#files)
- [Requirements](#requirements)
- [Directory Layout](#directory-layout)
- [Download](#download)
- [Installation](#installation)
- [Configuration](#configuration)
- [Monument Filtering](#monument-filtering)
- [Event Monitoring](#event-monitoring)
- [Timezone](#timezone)
- [Wipe Events](#wipe-events)
- [Log Files](#log-files)
- [Archiving and Retention](#archiving-and-retention)
- [Troubleshooting](#troubleshooting)
- [ChangeLog](#changelog)
- [Licence](#licence)

## Features

- Monitoring of player hits, downed players and kills.
- Monitoring of damage to and destruction of another player's structures.
- Monitoring of TC destruction and lock placement on another player's TC.
- Monitoring of lock placement on another player's wooden, sheet metal and armoured doors (single and double), and garage doors.
- Optional PvP monument filtering.
- Separate timestamped daily plain-text logs.
- Manual and scheduled Wipe Event suspension.
- Verified ZIP archives with optional automatic retention.
- Configuration via the Rust console or RCON.

### Customisation Options

Each event category can be enabled or disabled independently. Server owners can also configure monument filtering, the logging timezone, their wipe schedule, automatic Wipe Event suspension and archive retention. See [Configuration](#configuration) for all available settings.

## Files

| File | Purpose |
| --- | --- |
| `carborustem.cs` | CarboRustem plug-in |
| `CarboRustem.json` | Configuration (automatically generated) |
| `README.md` | Documentation |
| `LICENSE` | MIT licence |

## Requirements

A RustDedicated server with the Carbon framework and plug-in API enabled is required. Knowledge and experience of installing and using Carbon (or Oxide) plug-ins is a distinct advantage, but not essential.

No additional plug-ins, databases, web services or external compression utilities are required to run CarboRustem.

## Directory Layout

CarboRustem creates the following directories within Carbon's installation:

```text
carborustem-logs/
`-- archive/
```

The plug-in is installed in `carbon/plugins/` and its configuration file is created in `carbon/configs/`.

## Download

Download the files in this repository:

```bash
git clone https://github.com/FeroxiForge/carborustem.git
```


## Installation

Back up any previous plug-in and configuration. Place `carborustem.cs` in `carbon/plugins/`. Keep only one copy of the plug-in in that directory.

From the server console or RCON:

```text
c.reload carborustem
c.plugins
carborustem
```

## Configuration

Configuration is stored in `carbon/configs/CarboRustem.json`. The `carborustem` command is available to server owners and admins (auth level 2) via the F1 console, server console and RCON.

Run `carborustem` without arguments to display the current settings. Use `carborustem <setting> <value>` to change a setting. All on/off settings accept **1 (enabled)** or **0 (disabled)**. Setting names and timezone identifiers are case-insensitive. Valid changes take effect immediately and are saved to the configuration file. Invalid values are rejected. If editing the JSON file manually, reload the plug-in to apply the changes.

| Setting | Accepted values | Default | Description |
| --- | --- | --- | --- |
| `master` | 0, 1 | 1 | Enable event monitoring and archive maintenance |
| `player-hits` | 0, 1 | 1 | Record player-on-player damage |
| `player-downed` | 0, 1 | 1 | Record players downed by another player |
| `player-kills` | 0, 1 | 1 | Record player-on-player kills |
| `monument-filter` | 0, 1 | 0 | Exclude PvP events within native monument bounds |
| `structural-damage` | 0, 1 | 1 | Record damage to another player's structures |
| `structural-destruction` | 0, 1 | 1 | Record destruction of another player's structures, excluding TCs |
| `tool-cupboard-destruction` | 0, 1 | 1 | Record destruction of another player's TC |
| `tool-cupboard-lock-placement` | 0, 1 | 1 | Record lock placement on another player's TC |
| `door-lock-placement` | 0, 1 | 1 | Record lock placement on another player's supported doors |
| `timezone` | UTC or installed IANA timezone | UTC | Timezone for timestamps, log dates and the wipe calendar |
| `timezone log` | 0, 1 | 0 | Record changes to the configured timezone |
| `wipe-event` | 0, 1 | 0 | Manually suspend all event logging |
| `wipe-event-auto` | 0, 1 | 0 | Automatically suspend event logging during the final 24 hours before a wipe |
| `wipe-day` | 0 to 6 | 4 | Day of the week on which the wipe occurs |
| `wipe-cycle` | weekly, biweekly, monthly | monthly | Wipe frequency |
| `wipe-time` | HH:mm:ss | 00:00:01 | Time of the wipe, using the configured timezone |
| `wipe-week` | 1 to 4 | 1 | Occurrence of the selected weekday in a month |
| `wipe-anchor` | YYYY-MM-DD | Not set | Last known wipe date for a biweekly schedule |
| `archiving` | 0, 1 | 1 | Enable log archiving and archive retention |
| `archive-retention` | 0 to 2147483647 days | 0 | Delete archives of this age or older (0 disables deletion) |

From v1.4.8, use `player-downed` instead of `player-wounds`. The JSON configuration key `LogPlayerWounds` remains unchanged.

The master switch does not change the individual settings. Re-enabling it restores monitoring according to those settings and the effective Wipe Event state.

## Monument Filtering

Monument filtering applies to player hits, downed players and kills. It uses the **victim's position**, not the attacker's position.

```text
carborustem monument-filter 0
```

**Disabled (default):** all otherwise eligible PvP events are recorded, irrespective of whether the victim is inside or outside a monument. No monument boundary checks are performed.

```text
carborustem monument-filter 1
```

**Enabled:** CarboRustem checks the victim's position against the native monument bounds supplied by Rust via `MonumentInfo.IsInBounds()`. If Rust identifies that position as being inside a monument, the event is not recorded. If the game's native monument list is unavailable, the event is recorded rather than discarded.

For example, when filtering is enabled, a player outside a monument who kills a player inside its native bounds will not generate a kill record. A player inside a monument who kills a player outside its native bounds will generate a kill record, provided the other logging settings and event requirements are met.

**IMPORTANT NOTE:** `MonumentInfo.IsInBounds()` is an internal C# method in Rust's server assembly (`Assembly-CSharp.dll`). CarboRustem uses the game's monument boundaries, not its own.

**Native monument bounds are not necessarily the visible perimeter of a monument or the limits of its building-blocked area.** They are three-dimensional bounding boxes defined by the game. Their coverage can vary between monuments and map layouts, and not every location of interest is represented by the native monument list. Do not assume that a fence, road, wall or terrain feature coincides with a native boundary.

An event excluded by this filter leaves no PvP record in CarboRustem. The plug-in cannot recover an event it did not record. Leave `monument-filter 0` if you require records from both inside and outside monuments for administrative investigations.

The `monument` field in each PvP record indicates the following:

| Value | Meaning |
| --- | --- |
| `not_checked` | Filtering disabled. No boundary check was performed. |
| `outside_native_bounds` | Filtering enabled. The victim's position was not within any checked native monument bounds. |
| `unknown` | Filtering enabled, but the native monument list was unavailable. The event was retained. |

Monument filtering does not affect structural damage, structural destruction, TC destruction, TC lock placement or door lock placement. The individual PvP switches, master switch and Wipe Event settings still apply in both filtering modes.

## Event Monitoring

Only events with direct human-player attribution are recorded. NPCs, animals, missed shots and self-inflicted damage are excluded. The plug-in records the following events when their respective switches are enabled:

- **Player hits:** positive damage reported by Rust against another human player.
- **Player downed:** a player entering Rust's wounded state as a result of damage attributed to another human player. The event is recorded as `DOWNED`.
- **Player kills:** deaths attributed to another human player by Rust. A kill may have corresponding hit and downed records.
- **Structural damage and destruction:** another player's building blocks, doors, TCs and supported window bars, window glass, embrasures, shutters, ladder hatches, cell walls and fence frames. General deployables and entities without a valid Steam player owner are excluded. Damage to your own property is not recorded.
- **TC destruction:** destruction of another player's TC, including the observed lock type, lock state and attacker authorisation. TC damage is recorded in the structural damage log; TC destruction has its own log.
- **TC lock placement:** successful placement of a key lock or code lock on another player's TC. Later lock removal, unlocking and code changes are not monitored. No lock codes or keys are recorded.
- **Door lock placement:** successful placement of a key lock or code lock on another player's wooden, sheet metal or armoured single or double door, or garage door. Locks placed on your own doors, boxes, other containers, gates and hatches are not recorded. Later lock removal, unlocking and code changes are not monitored. No lock codes or keys are recorded.

An authorised player damaging another player's property or fitting a lock to another player's TC or supported door is still recorded. Ownership refers to the entity's game-reported `OwnerID`, not whether the attacker is authorised.

Damage from explosives, ammunition, melee and other sources is recorded when it affects another player or another player's eligible structures. Explosive launches, throws and gunfire alone are not recorded. Decay and destruction without direct human-player attribution are excluded.

## Timezone

Timestamps and daily log filenames use the configured timezone. Use an installed IANA identifier, for example:

```text
carborustem timezone America/Detroit
carborustem timezone Asia/Tokyo
carborustem timezone Europe/London
carborustem timezone UTC
```

Timezone changes are recorded only when timezone logging and the master switch are enabled and a Wipe Event suspension is not in effect. The new timezone is used for the timestamp and filename. 

**NOTE:** Local timestamps can repeat when daylight saving time ends. UTC avoids any such ambiguity.

## Wipe Events

Set the wipe date and time to the end of the Wipe Event, **not** when you want the 24-hour Wipe Event to begin. CarboRustem does not wipe the server or detect an actual wipe. It follows the server owner's configured schedule.

Set `carborustem wipe-event-auto 1` to automatically suspend all new event and timezone logging for the 24 hours preceding the configured wipe. Monitoring resumes at the configured wipe deadline, subject to the master switch, manual suspension and individual settings. No server restart is required.

Set `carborustem wipe-event-auto 0` (default) to continue logging throughout the Wipe Event unless manually suspended.

Weekday values:

| Sunday | Monday | Tuesday | Wednesday | Thursday | Friday | Saturday |
| --- | --- | --- | --- | --- | --- | --- |
| 0 | 1 | 2 | 3 | 4 | 5 | 6 |

- **weekly:** the selected weekday every seven days.
- **biweekly:** every 14 days, calculated from the last known wipe date (`wipe-anchor`). The anchor must not be in the future and must fall on the configured `wipe-day`.
- **monthly:** the first, second, third or fourth occurrence of `wipe-day` each month (`wipe-week`). A fifth occurrence is ignored.

### Example CarboRustem Wipe Settings

For a monthly wipe on the first Thursday at 19:00 UTC:

```text
carborustem timezone UTC
carborustem wipe-day 4
carborustem wipe-cycle monthly
carborustem wipe-week 1
carborustem wipe-time 19:00:00
carborustem wipe-event-auto 1
```

Monitoring is suspended from Wednesday at 19:00 until Thursday at 19:00. Previously accepted records are flushed, not discarded.

For a biweekly schedule, set a valid anchor before selecting the cycle. When changing an existing calendar it may be necessary to temporarily disable both calendar-dependent settings:

```text
carborustem wipe-event-auto 0
carborustem archiving 0
carborustem wipe-day 4
carborustem wipe-anchor 2026-12-03
carborustem wipe-cycle biweekly
carborustem wipe-time 19:00:00
carborustem archiving 1
carborustem wipe-event-auto 1
```

If supplied, a weekly anchor must also match the selected weekday. The automatic suspension is 24 elapsed hours, including across daylight-saving changes. An invalid local deadline during a clock change advances to the next valid minute; an ambiguous deadline uses standard time. Use UTC for a fixed UTC wipe schedule.

Manual suspension is independent:

```text
carborustem wipe-event 1
carborustem wipe-event 0
```

The first command suspends logging until the manual switch is cleared. The second clears manual suspension but does not override an active automatic Wipe Event. Restarting the server or reloading the plug-in recalculates the schedule without resetting `master` or `wipe-event`.

The status output includes `wipe-event-effective`, `next-wipe`, `scheduled-wipe-event-start` and `archive-closed-before` when applicable.

## Log Files

Log files are stored in `carbon/carborustem-logs/`:

```text
player-hits-YYYY-MM-DD.log
player-downed-YYYY-MM-DD.log
player-kills-YYYY-MM-DD.log
structural-damage-YYYY-MM-DD.log
structural-destruction-YYYY-MM-DD.log
tool-cupboard-destruction-YYYY-MM-DD.log
tool-cupboard-lock-placement-YYYY-MM-DD.log
door-lock-placement-YYYY-MM-DD.log
timezone-changes-YYYY-MM-DD.log
```

Compressed log archives are stored in the `archive/` subdirectory.

Logs are plain UTF-8 text. Files are created as needed, with one event per line and a timestamp in `YYYY-MM-DD hh:mm:ss` format (24-hour clock). Coordinates and distances are recorded at the time of the event.

Example PvP record (illustrative data):

```text
2026-12-28 18:01:02 HIT attacker="Player_A" attacker_id=76561198000000001 attacker_pos=(10.00,20.00,30.00) victim="Player_B" victim_id=76561198000000002 victim_pos=(12.00,20.00,33.00) grid="K14" distance_m=3.61 monument=not_checked weapon="ak47u.entity" projectile="riflebullet" source="player" damage_type=Bullet damage_reported=15.00
```

PvP records include both players' names, Steam IDs and positions, the victim's map grid and the distance between the players. Structural records include the attacker's details and the target's owner ID, prefab, position and grid, plus the building grade where applicable.

`damage_reported` is the damage reported by Rust at the hook, not necessarily the final loss of health. Weapon, projectile and damage information depend on what the game exposes. Positions reflect the event, not necessarily the original firing or explosive placement positions. Deaths and damage for which the game supplies no direct human attacker may be absent; no attacker is inferred from earlier events.

For TC destruction, `locked=1` means a lock was observed in the locked state, and `locked=0` means it was observed in the unlocked state. If no lock is observed when the destruction hook runs, the record contains `lock_type=none_observed locked=unknown`. This does not prove the TC was unlocked beforehand.

Door lock placement records include the player and owner IDs, player name, door prefab, position, map grid and lock type. `player_tc_authorised` is `1` if the player is authorised on the TC reported by Rust for the door, `0` if not authorised, or `unknown` if no TC is reported.

The plug-in buffers records and flushes them after five seconds, sooner if the buffer reaches 256 records or 65,536 characters. It also flushes on configuration changes, server saves and plug-in unload. A crash or failed disk write can result in lost records. Write failures are reported to the server console.

## Archiving and Retention

Archiving follows the configured wipe calendar independently of automatic Wipe Event suspension.

```text
carborustem archiving 1
carborustem archive-retention 0
```

At the wipe deadline, daily logs dated strictly before the wipe date become eligible for archiving. The log for the wipe date itself remains in place until a later wipe cutoff.

Existing `player-wounds-YYYY-MM-DD.log` files from previous versions remain eligible for archiving.

An ordinary server restart does not cause logs to be archived. On startup, CarboRustem recalculates the wipe schedule, archives any outstanding eligible logs if `master 1` and `archiving 1` are set and continues logging according to the saved settings. Active logs are retained. Outstanding archives are also checked at daily maintenance boundaries.

Archives are stored in `carborustem-logs/archive/` and named `carborustem-YYYY-MM-DD_HH-mm-ssZ.zip`. Archive filenames use UTC. Compression runs in a background task using the standard C# ZIP API (`CompressionLevel.Optimal`). Each archive is verified against the source filenames, sizes and SHA-256 hashes before publication. Source files are checked again before removal. If archiving fails, unarchived originals are retained. An interrupted archive job can result in duplicate archived data, rather than the deliberate removal of unverified source files.

Set a positive retention period to remove completed CarboRustem ZIP archives at or beyond the specified age, measured from the timestamp in the archive filename:

```text
carborustem archive-retention 90
```

The default of 0 keeps archives indefinitely. Retention does not delete active logs, unrelated files or archives in other formats. Both archive creation and retention require `master 1` and `archiving 1`. An archive already in progress may finish after either setting is disabled. The plug-in will not remove its source files if either setting is still disabled when the archive job is finalised.

On Linux, inspect an archive using any ZIP-compatible utility, for example:

```bash
unzip -t carborustem-2027-01-07_19-00-00Z.zip
unzip -l carborustem-2027-01-07_19-00-00Z.zip
```

**TIP:** On Debian/Ubuntu based Linux systems, `sudo apt install unzip` will install the package if it's missing.

Windows users may use tools such as [7-Zip](https://www.7-zip.org/) for viewing and extracting the contents of .zip archives.

## Troubleshooting

### Upgrading To CarboRustem v1.4.8

CarboRustem v1.4.8 uses different JSON configuration parameters than previous versions. So the JSON file needs to be deleted or edited first.

How to upgrade from CarboRustem v1.4.5 to v1.4.8 

- Copy the carborustem.cs v1.4.8 file to ther Carbon plugin directory:

```bash
cp carborustem.cs /path-to/carbon/plugins/carborustem.cs
```
*Or use your preferred SFTP client to do this.*

- On Linux command line using [RustACS](https://github.com/FeroxiForge/rustacs):

```bash
~$ sudo rm /path-to/carbon/configs/CarboRustem.json
~$ rustacs c.reload carborustem
~$ rustacs carbotustem
```

- In Rust F1 Console interface:

```text
 c.delete "configs/CarboRustem.json"
 c.reload carborustem
 carbotustem
```

### Errors and Issues

| Problem | What to check |
| --- | --- |
| CarboRustem does not load | Run `c.plugins` and check the server console for compilation errors. Check that `carborustem.cs` is in the plug-in directory and that there is no second copy. |
| Configuration or log files cannot be created or written | Check ownership and permissions of the Carbon configuration and `carborustem-logs` directories. |
| A configuration value is rejected | Check the setting name, accepted values and syntax in [Configuration](#configuration). If editing the JSON file, correct invalid values and reload CarboRustem. |
| The command is rejected for insufficient authorisation | Use an account with auth level 2, the server console or RCON. |
| Timezone identifier rejected | Check that the identifier is valid and supported by the host operating system. |
| Expected events do not appear in the logs | Run `carborustem` and check the master switch, relevant event switch, effective Wipe Event state and monument filter where applicable. Allow up to five seconds for buffered records to be written. See [Event Monitoring](#event-monitoring) for what is recorded. |
| Wipe schedule is incorrect | Check `timezone`, `wipe-day`, `wipe-cycle`, `wipe-time` and, where applicable, `wipe-week` or `wipe-anchor`. The configured time is the wipe deadline. |
| An archive is not created | Check `master`, `archiving` and the `archive-closed-before` date in the status output. Only logs dated before that cutoff are eligible. Check the server console for archive errors. |

When reporting a CarboRustem issue, include the plug-in version, relevant settings and any error messages from the server console.

## ChangeLog

The main purpose of the ChangeLog is to provide a curated, transparent chronological record of notable updates and revisions to CarboRustem.

[ChangeLog](CHANGELOG.md)

## Licence

CarboRustem is released under the [MIT License](LICENSE).

Copyright © 2026 Penthux.NET (rust.penthux.net)

\# F3F0     
\# 14N4<3:\*
