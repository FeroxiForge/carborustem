// CarboRustem - Carbon Rust Event Monitor
// 
// Reference: System.IO.Compression
//
// Feroxi Forge plugin with event monitoring and logging, scheduled Wipe 
// Events, and verified compressed log archives.
//
// Project URL: https://github.com/FeroxiForge/carborustem
//
// 2026-12-27 - v0.0.1 - F3F0 : proof of concept
// 2026-12-28 - v0.1.0 - F3F0 : phase 1 alpha test
// 2026-12-28 - v0.2.1 - F3F0 : phase 2 alpha test
// 2026-12-28 - v0.3.2 - F3F0 : phase 3 alpha test
// 2026-12-28 - v0.4.3 - F3F0 : monument filtering alpha test
// 2026-12-29 - v0.4.3 - Iana : code fixes in beta testing
// 2026-12-29 - v1.4.3 - F3F0 : release version
// 2026-12-29 - v1.4.5 - F3F0 : door lock placement monitoring
// 2026-12-30 - v1.4.8 - Iana : changed player-wounds to player-downed
//
// CarboRustem is a silent backend monitoring and logging tool that 
// records player combat, damage to other player protected property,
// and lock placement on other players' TCs and doors, without modifying
// server settings or affecting gameplay. It's a Carbon plugin for
// RustDedicated servers written in C#.
//
// ###
//
// MIT License
//
// Copyright (c) 2026 Penthux.NET (rust.penthux.net)
// 
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
// 
// The above copyright notice and this permission notice shall be included in 
// all copies or substantial portions of the Software.
// 
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.
//
// ###


using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Carbon.Core;
using Oxide.Plugins;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Carbon.Plugins
{
    [Info("CarboRustem", "FeroxiForge", "1.4.8")]
    [Description("Carbon Rust Event Monitor - RustDedicated server plug-in")]
    public class CarboRustem : CarbonPlugin
    {
        private const string LogDirectoryName = "carborustem-logs";
        private const string ArchiveDirectoryName = "archive";
        private const string TimestampFormat = "yyyy-MM-dd HH:mm:ss";
        private const string DateFormat = "yyyy-MM-dd";
        private const string TimeFormat = "HH:mm:ss";

        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        private static readonly Encoding LogEncoding = new UTF8Encoding(false);

        private Settings settings;
        private TimeZoneInfo timeZone;
        private string logDirectory;

        private const float FlushDelaySeconds = 5f;
        private const int MaxPendingRecords = 256;
        private const int MaxPendingChars = 65536;
        private readonly Dictionary<string, List<string>> pendingLogs =
            new Dictionary<string, List<string>>();
        private int pendingCount;
        private int pendingChars;
        private Timer flushTimer;
        private bool damageHook;
        private bool downedHook;
        private bool deathHook;
        private bool lockPlacementHook;
        private Timer automationTimer;
        private Timer archiveTimer;
        private Task<ArchiveResult> archiveTask;
        private bool scheduledWipeEvent;
        private DateTime? nextWipeDeadlineUtc;
        private DateTime? scheduledWipeStartUtc;
        private DateTime? archiveCutoff;

        // Automatic suspension is opt-in; retention does not delete archives by default.
        private sealed class Settings
        {
            public int Master = 1;
            public int LogPlayerHits = 1;
            public int LogPlayerDowned = 1;
            public int LogPlayerKills = 1;
            public int MonumentFilter = 0;
            public int LogStructuralDamage = 1;
            public int LogStructuralDestruction = 1;
            public int LogToolCupboardDestruction = 1;
            public int LogToolCupboardLockPlacement = 1;
            public int LogDoorLockPlacement = 1;
            public string TimeZone = "UTC";
            public int TimeZoneLog = 0;
            public int WipeEvent = 0;
            public int WipeEventSchedule = 0;
            public int WipeDay = 4;
            public string WipeCycle = "monthly";
            public string WipeTime = "00:00:01";
            public int WipeWeek = 1;
            public string WipeAnchor = "";
            public int Archiving = 1;
            public int ArchiveRetentionDays = 0;

            public Settings Copy()
            {
                return (Settings)MemberwiseClone();
            }
        }

        protected override void LoadDefaultConfig()
        {
            settings = new Settings();
        }

        protected override void LoadConfig()
        {
            try
            {
                base.LoadConfig();
                JObject stored = Config.ReadObject<JObject>();
                if (stored == null)
                    throw new ArgumentException("Configuration is empty.");

                // JSON numbers must be numbers, not strings or Boolean values.
                // Reject unexpected properties instead of silently discarding them.
                JObject schema = JObject.FromObject(new Settings());
                foreach (JProperty property in stored.Properties())
                {
                    JToken expected = schema[property.Name];
                    if (expected == null || property.Value.Type != expected.Type)
                        throw new ArgumentException("Invalid configuration parameter: " + property.Name);
                }

                Settings candidate = stored.ToObject<Settings>();
                TimeZoneInfo candidateZone = Validate(candidate);

                // Populate missing defaults and canonical identifiers after validation.
                if (!JToken.DeepEquals(stored, JObject.FromObject(candidate)))
                    Config.WriteObject(candidate, true);
                settings = candidate;
                timeZone = candidateZone;
            }
            catch (Exception exception)
            {
                // Reject invalid configuration rather than quietly resetting values.
                settings = null;
                timeZone = null;
                PrintError("Unable to load configuration: " + exception.Message);
            }
        }

        protected override void SaveConfig()
        {
            if (settings != null)
                Config.WriteObject(settings, true);
        }

        private void Init()
        {
            Unsubscribe(nameof(OnEntityTakeDamage));
            Unsubscribe(nameof(OnPlayerWound));
            Unsubscribe(nameof(OnEntityDeath));
            Unsubscribe(nameof(OnItemDeployed));
            if (settings == null)
            {
                PrintError("Correct CarboRustem.json and reload CarboRustem.");
                return;
            }

            try
            {
                // Derive our directory from Carbon's configured location, not cwd.
                DirectoryInfo configDirectory = new DirectoryInfo(
                    Path.GetFullPath(Defines.GetConfigsFolder()));
                logDirectory = Path.Combine(configDirectory.Parent.FullName, LogDirectoryName);

                Directory.CreateDirectory(logDirectory);
                Directory.CreateDirectory(Path.Combine(logDirectory, ArchiveDirectoryName));

                Puts("Carbon Rust Event Monitor initialised.");
            }
            catch (Exception exception)
            {
                logDirectory = null;
                PrintError("Unable to initialise log directory: " + exception.Message);
            }

            RefreshAutomation();
        }

        private static bool IsSwitch(int value)
        {
            return value == 0 || value == 1;
        }

        private static int ReadSwitch(string value)
        {
            if (value == "0") return 0;
            if (value == "1") return 1;
            throw new ArgumentException("Expected 0 (disabled) or 1 (enabled).");
        }

        private static int ReadInteger(string value, int minimum, int maximum)
        {
            int number;
            if (!int.TryParse(value, NumberStyles.None, Invariant, out number) ||
                number < minimum || number > maximum)
            {
                throw new ArgumentException("Expected an integer from " +
                    minimum.ToString(Invariant) + " to " + maximum.ToString(Invariant) + ".");
            }
            return number;
        }

        private static DateTime ReadDate(string value)
        {
            DateTime date;
            if (!DateTime.TryParseExact(value, DateFormat, Invariant,
                DateTimeStyles.None, out date))
                throw new ArgumentException("Expected a valid date in YYYY-MM-DD format.");
            return date.Date;
        }

        private static void ValidateTime(string value)
        {
            DateTime parsed;
            if (!DateTime.TryParseExact(value, TimeFormat, Invariant,
                DateTimeStyles.None, out parsed))
                throw new ArgumentException("Expected a 24-hour time in HH:mm:ss format.");
        }

        private static TimeZoneInfo ResolveTimeZone(string value)
        {
            if (string.Equals(value, "UTC", StringComparison.OrdinalIgnoreCase))
                return TimeZoneInfo.Utc;

            if (!string.IsNullOrEmpty(value))
            {
                // Linux zone identifiers are case-sensitive at the OS level.
                // Resolve the administrator's input to the canonical host identifier.
                foreach (TimeZoneInfo zone in TimeZoneInfo.GetSystemTimeZones())
                {
                    if (string.Equals(zone.Id, value, StringComparison.OrdinalIgnoreCase))
                        return zone;
                }
            }

            throw new ArgumentException("Unknown time zone. Use UTC or an installed IANA identifier.");
        }

        private static TimeZoneInfo Validate(Settings value)
        {
            if (value == null)
                throw new ArgumentException("Configuration is empty.");

            if (!IsSwitch(value.Master) ||
                !IsSwitch(value.LogPlayerHits) ||
                !IsSwitch(value.LogPlayerDowned) ||
                !IsSwitch(value.LogPlayerKills) ||
                !IsSwitch(value.MonumentFilter) ||
                !IsSwitch(value.LogStructuralDamage) ||
                !IsSwitch(value.LogStructuralDestruction) ||
                !IsSwitch(value.LogToolCupboardDestruction) ||
                !IsSwitch(value.LogToolCupboardLockPlacement) ||
                !IsSwitch(value.LogDoorLockPlacement) ||
                !IsSwitch(value.TimeZoneLog) ||
                !IsSwitch(value.WipeEvent) ||
                !IsSwitch(value.WipeEventSchedule) ||
                !IsSwitch(value.Archiving))
                throw new ArgumentException("All on/off settings must be 0 or 1.");

            TimeZoneInfo zone = ResolveTimeZone(value.TimeZone);
            value.TimeZone = zone.Id;

            if (value.WipeDay < 0 || value.WipeDay > 6)
                throw new ArgumentException("wipe-day must be between 0 and 6.");
            if (value.WipeWeek < 1 || value.WipeWeek > 4)
                throw new ArgumentException("wipe-week must be between 1 and 4.");

            value.WipeCycle = (value.WipeCycle ?? "").ToLowerInvariant();
            if (value.WipeCycle != "weekly" &&
                value.WipeCycle != "biweekly" &&
                value.WipeCycle != "monthly")
                throw new ArgumentException("wipe-cycle must be weekly, biweekly or monthly.");

            ValidateTime(value.WipeTime);

            DateTime anchor = default(DateTime);
            if (!string.IsNullOrEmpty(value.WipeAnchor))
            {
                anchor = ReadDate(value.WipeAnchor);
                DateTime today = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone).Date;
                if (anchor > today)
                    throw new ArgumentException("wipe-anchor must be a last known wipe date, not a future date.");
            }

            // The calendar is required whenever automatic suspension or archiving is enabled.
            bool calendarEnabled = value.WipeEventSchedule == 1 || value.Archiving == 1;
            if (calendarEnabled && value.WipeCycle == "biweekly" &&
                string.IsNullOrEmpty(value.WipeAnchor))
                throw new ArgumentException("A biweekly schedule requires wipe-anchor.");

            if (calendarEnabled && value.WipeCycle != "monthly" &&
                !string.IsNullOrEmpty(value.WipeAnchor) &&
                (int)anchor.DayOfWeek != value.WipeDay)
                throw new ArgumentException("wipe-anchor must match wipe-day.");

            if (value.ArchiveRetentionDays < 0)
                throw new ArgumentException("archive-retention must be a non-negative number of days.");

            return zone;
        }

        // One owner-only command for the server console, RCON and F1.
        [ConsoleCommand("carborustem"), AuthLevel(2)]
        private void CommandCarboRustem(ConsoleSystem.Arg arg)
        {
            if (settings == null)
            {
                arg.ReplyWith("Invalid configuration. Correct CarboRustem.json and reload the plugin.");
                return;
            }

            var args = arg.Args;
            if (args == null || args.Length == 0)
            {
                arg.ReplyWith(Status());
                return;
            }

            string key = arg.GetString(0).ToLowerInvariant();

            if (key == "timezone" && args.Length == 1)
            {
                arg.ReplyWith("timezone = " + settings.TimeZone);
                return;
            }

            // Validate a copy; rejected input must not alter the live settings.
            Settings candidate = settings.Copy();
            TimeZoneInfo candidateZone;

            try
            {
                if (key == "timezone" && args.Length == 3 &&
                    string.Equals(arg.GetString(1), "log", StringComparison.OrdinalIgnoreCase))
                {
                    candidate.TimeZoneLog = ReadSwitch(arg.GetString(2));
                }
                else
                {
                    if (args.Length != 2)
                        throw new ArgumentException("Use carborustem <setting> <value>, or carborustem timezone log <0|1>.");

                    ApplySetting(candidate, key, arg.GetString(1));
                }

                candidateZone = Validate(candidate);
            }
            catch (Exception exception)
            {
                arg.ReplyWith("Rejected: " + exception.Message);
                return;
            }

            // Save before replacing the active configuration.
            try
            {
                Config.WriteObject(candidate, true);
            }
            catch (Exception exception)
            {
                arg.ReplyWith("Unable to save configuration: " + exception.Message);
                return;
            }

            string previousZone = settings.TimeZone;
            settings = candidate;
            timeZone = candidateZone;

            FlushPendingLogs();
            RefreshAutomation();

            // No new log entries during a manual or scheduled Wipe Event.
            if (settings.Master == 1 && !EffectiveWipeEvent && settings.TimeZoneLog == 1 &&
                !string.Equals(previousZone, settings.TimeZone, StringComparison.Ordinal))
            {
                WriteTimeZoneChange(previousZone);
            }

            arg.ReplyWith("Saved.");
        }

        private static void ApplySetting(Settings value, string key, string input)
        {
            switch (key)
            {
                case "master": value.Master = ReadSwitch(input); break;
                case "player-hits": value.LogPlayerHits = ReadSwitch(input); break;
                case "player-downed": value.LogPlayerDowned = ReadSwitch(input); break;
                case "player-kills": value.LogPlayerKills = ReadSwitch(input); break;
                case "monument-filter": value.MonumentFilter = ReadSwitch(input); break;
                case "structural-damage": value.LogStructuralDamage = ReadSwitch(input); break;
                case "structural-destruction": value.LogStructuralDestruction = ReadSwitch(input); break;
                case "tool-cupboard-destruction": value.LogToolCupboardDestruction = ReadSwitch(input); break;
                case "tool-cupboard-lock-placement": value.LogToolCupboardLockPlacement = ReadSwitch(input); break;
                case "door-lock-placement": value.LogDoorLockPlacement = ReadSwitch(input); break;
                case "timezone": value.TimeZone = input; break;
                case "wipe-event": value.WipeEvent = ReadSwitch(input); break;
                case "wipe-event-auto": value.WipeEventSchedule = ReadSwitch(input); break;
                case "wipe-day": value.WipeDay = ReadInteger(input, 0, 6); break;
                case "wipe-cycle": value.WipeCycle = input; break;
                case "wipe-time": value.WipeTime = input; break;
                case "wipe-week": value.WipeWeek = ReadInteger(input, 1, 4); break;
                case "wipe-anchor": value.WipeAnchor = input; ReadDate(input); break;
                case "archiving": value.Archiving = ReadSwitch(input); break;
                case "archive-retention":
                    value.ArchiveRetentionDays = ReadInteger(input, 0, int.MaxValue);
                    break;
                default: throw new ArgumentException("Unknown setting: " + key);
            }
        }

        private string Status()
        {
            return string.Join("\n", new[]
            {
                "carborustem " + Version.ToString(),
                "master = " + settings.Master,
                "player-hits = " + settings.LogPlayerHits,
                "player-downed = " + settings.LogPlayerDowned,
                "player-kills = " + settings.LogPlayerKills,
                "monument-filter = " + settings.MonumentFilter,
                "structural-damage = " + settings.LogStructuralDamage,
                "structural-destruction = " + settings.LogStructuralDestruction,
                "tool-cupboard-destruction = " + settings.LogToolCupboardDestruction,
                "tool-cupboard-lock-placement = " + settings.LogToolCupboardLockPlacement,
                "door-lock-placement = " + settings.LogDoorLockPlacement,
                "timezone = " + settings.TimeZone,
                "timezone log = " + settings.TimeZoneLog,
                "wipe-event = " + settings.WipeEvent,
                "wipe-event-auto = " + settings.WipeEventSchedule,
                "wipe-event-effective = " + (EffectiveWipeEvent ? "1" : "0"),
                "wipe-day = " + settings.WipeDay,
                "wipe-cycle = " + settings.WipeCycle,
                "wipe-time = " + settings.WipeTime,
                "wipe-week = " + settings.WipeWeek,
                "wipe-anchor = " + (string.IsNullOrEmpty(settings.WipeAnchor) ? "(not set)" : settings.WipeAnchor),
                "archiving = " + settings.Archiving,
                "archive-retention = " + settings.ArchiveRetentionDays,
                "event-monitoring = " + (damageHook || downedHook || deathHook || lockPlacementHook ? "active" : "suspended"),
                "next-wipe = " + ScheduleTime(nextWipeDeadlineUtc),
                "scheduled-wipe-event-start = " + ScheduleTime(scheduledWipeStartUtc),
                "archive-closed-before = " + (settings.Archiving == 1 && archiveCutoff.HasValue
                    ? archiveCutoff.Value.ToString(DateFormat, Invariant) : "(disabled)")
            });
        }

        // Manual suspension is independent of the calculated 24-hour window.
        private bool EffectiveWipeEvent
        {
            get { return settings != null && (settings.WipeEvent == 1 || scheduledWipeEvent); }
        }

        // Subscribe only to hooks needed by enabled event categories.
        private bool MonitoringEnabled
        {
            get
            {
                return settings != null && logDirectory != null &&
                    settings.Master == 1 && !EffectiveWipeEvent;
            }
        }

        private void RefreshHooks()
        {
            bool enabled = MonitoringEnabled;
            SetHook(nameof(OnEntityTakeDamage), ref damageHook, enabled &&
                (settings.LogPlayerHits == 1 || settings.LogStructuralDamage == 1));
            SetHook(nameof(OnPlayerWound), ref downedHook, enabled &&
                settings.LogPlayerDowned == 1);
            SetHook(nameof(OnEntityDeath), ref deathHook, enabled &&
                (settings.LogPlayerKills == 1 || settings.LogStructuralDestruction == 1 ||
                 settings.LogToolCupboardDestruction == 1));
            SetHook(nameof(OnItemDeployed), ref lockPlacementHook, enabled &&
                (settings.LogToolCupboardLockPlacement == 1 || settings.LogDoorLockPlacement == 1));
        }

        private void SetHook(string name, ref bool subscribed, bool required)
        {
            if (subscribed == required)
                return;

            if (required)
                Subscribe(name);
            else
                Unsubscribe(name);

            subscribed = required;
        }

        // The configured date and time mark the end of a 24-hour Wipe Event.
        private static DateTime WipeDate(Settings value, DateTime day)
        {
            if (value.WipeCycle == "monthly")
            {
                DateTime first = new DateTime(day.Year, day.Month, 1);
                int offset = (value.WipeDay - (int)first.DayOfWeek + 7) % 7;
                return first.AddDays(offset + 7 * (value.WipeWeek - 1));
            }

            if (value.WipeCycle == "biweekly")
            {
                DateTime anchor = ReadDate(value.WipeAnchor);
                int days = (day.Date - anchor).Days;
                return day.Date.AddDays(-((days % 14 + 14) % 14));
            }

            return day.Date.AddDays(-(((int)day.DayOfWeek - value.WipeDay + 7) % 7));
        }

        private static DateTime LocalToUtc(DateTime local, TimeZoneInfo zone)
        {
            local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
            // A nonexistent wall-clock time moves forward to the next valid time.
            while (zone.IsInvalidTime(local))
                local = local.AddMinutes(1);
            return TimeZoneInfo.ConvertTimeToUtc(local, zone);
        }

        private static DateTime WipeDeadlineUtc(Settings value, TimeZoneInfo zone, DateTime date)
        {
            TimeSpan time = DateTime.ParseExact(value.WipeTime, TimeFormat, Invariant).TimeOfDay;
            return LocalToUtc(date.Date.Add(time), zone);
        }

        private static DateTime AdjacentWipeDate(Settings value, DateTime date, int direction)
        {
            if (value.WipeCycle == "monthly")
                return WipeDate(value, date.AddMonths(direction));
            return date.AddDays(direction * (value.WipeCycle == "biweekly" ? 14 : 7));
        }

        private void RefreshAutomation()
        {
            if (automationTimer != null)
            {
                automationTimer.Destroy();
                automationTimer = null;
            }

            bool previouslyScheduled = scheduledWipeEvent;
            scheduledWipeEvent = false;
            nextWipeDeadlineUtc = null;
            scheduledWipeStartUtc = null;
            archiveCutoff = null;

            if (settings == null || logDirectory == null)
                return;

            DateTime utc = DateTime.UtcNow;
            DateTime local = TimeZoneInfo.ConvertTimeFromUtc(utc, timeZone);
            DateTime next = DateTime.MaxValue;

            // Archiving has its own switch and uses the same wipe calendar.
            if (settings.WipeEventSchedule == 1 || settings.Archiving == 1)
            {
                DateTime date = WipeDate(settings, local.Date);
                DateTime deadline = WipeDeadlineUtc(settings, timeZone, date);
                if (deadline <= utc)
                {
                    date = AdjacentWipeDate(settings, date, 1);
                    deadline = WipeDeadlineUtc(settings, timeZone, date);
                }

                nextWipeDeadlineUtc = deadline;
                DateTime previousDate = AdjacentWipeDate(settings, date, -1);
                DateTime previousDeadline = WipeDeadlineUtc(settings, timeZone, previousDate);
                archiveCutoff = TimeZoneInfo.ConvertTimeFromUtc(previousDeadline, timeZone).Date;
                next = deadline;

                if (settings.WipeEventSchedule == 1)
                {
                    DateTime start = deadline.AddHours(-24);
                    scheduledWipeStartUtc = start;
                    scheduledWipeEvent = utc >= start;
                    if (!scheduledWipeEvent)
                        next = start;
                }
            }

            RefreshHooks();
            if (previouslyScheduled != scheduledWipeEvent)
                FlushPendingLogs();

            if (settings.Master == 1 && settings.Archiving == 1)
            {
                RunArchiveMaintenance();
                // A daily maintenance boundary also retries interrupted archives.
                DateTime midnight = LocalToUtc(local.Date.AddDays(1), timeZone);
                if (midnight < next)
                    next = midnight;
            }

            if (settings.Master != 1 || next == DateTime.MaxValue)
                return;

            // A one-shot timer at the next boundary, never a per-frame check.
            float delay = (float)Math.Max(0.1, (next - DateTime.UtcNow).TotalSeconds);
            automationTimer = timer.Once(delay, () =>
            {
                automationTimer = null;
                RefreshAutomation();
            });
        }

        private string ScheduleTime(DateTime? utc)
        {
            return utc.HasValue
                ? TimeZoneInfo.ConvertTimeFromUtc(utc.Value, timeZone).ToString(TimestampFormat, Invariant)
                : "(not scheduled)";
        }

        private static readonly string[] LogCategories =
        {
            "player-hits", "player-downed", "player-kills", "structural-damage",
            "structural-destruction", "tool-cupboard-destruction",
            "tool-cupboard-lock-placement", "door-lock-placement", "timezone-changes"
        };

        private const string ArchivePrefix = "carborustem-";
        private const string ArchiveStampFormat = "yyyy-MM-dd_HH-mm-ss'Z'";
        private const string ArchiveSuffix = ".zip";

        private sealed class ArchiveInput
        {
            public string Name;
            public long Length;
            public DateTime ModifiedUtc;
        }

        private sealed class ArchiveResult
        {
            public string ArchivePath;
            public List<ArchiveInput> Inputs;
            public string Error;
        }

        private static bool TryLogDate(string name, out DateTime date)
        {
            date = default(DateTime);
            if (!name.EndsWith(".log", StringComparison.Ordinal))
                return false;

            foreach (string category in LogCategories)
            {
                string prefix = category + "-";
                if (name.StartsWith(prefix, StringComparison.Ordinal) &&
                    name.Length == prefix.Length + 10 + 4)
                    return DateTime.TryParseExact(name.Substring(prefix.Length, 10),
                        DateFormat, Invariant, DateTimeStyles.None, out date);
            }
            return false;
        }

        private static bool IsRegularFile(FileInfo file)
        {
            return file.Exists &&
                (file.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == 0;
        }

        private static bool MatchesArchiveInput(string directory, ArchiveInput input)
        {
            FileInfo file = new FileInfo(Path.Combine(directory, input.Name));
            return IsRegularFile(file) && file.Length == input.Length &&
                file.LastWriteTimeUtc == input.ModifiedUtc;
        }

        private void RunArchiveMaintenance()
        {
            if (archiveTask != null || !archiveCutoff.HasValue)
                return;

            try
            {
                ApplyArchiveRetention();
                FlushPendingLogs();

                DateTime cutoff = archiveCutoff.Value;
                List<ArchiveInput> inputs = new List<ArchiveInput>();
                foreach (string path in Directory.EnumerateFiles(logDirectory, "*.log"))
                {
                    FileInfo file = new FileInfo(path);
                    DateTime date;
                    if (TryLogDate(file.Name, out date) && date < cutoff && IsRegularFile(file))
                        inputs.Add(new ArchiveInput
                        {
                            Name = file.Name,
                            Length = file.Length,
                            ModifiedUtc = file.LastWriteTimeUtc
                        });
                }
                if (inputs.Count == 0)
                    return;

                // The worker performs file I/O only; no Carbon or Unity calls.
                string directory = logDirectory;
                archiveTask = Task.Run(() => CreateArchive(directory, inputs));
                AwaitArchive();
            }
            catch (Exception exception)
            {
                PrintError("Archive maintenance failed: " + exception.Message);
            }
        }

        private static void CreateAndVerifyZip(string directory, string tempPath, List<ArchiveInput> inputs)
        {
            using (FileStream file = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write))
            using (ZipArchive archive = new ZipArchive(file, ZipArchiveMode.Create))
            {
                foreach (ArchiveInput input in inputs)
                {
                    ZipArchiveEntry entry = archive.CreateEntry(input.Name,
                        System.IO.Compression.CompressionLevel.Optimal);
                    using (FileStream source = File.OpenRead(Path.Combine(directory, input.Name)))
                    using (Stream destination = entry.Open())
                        source.CopyTo(destination);
                }
            }

            // Reopen the completed ZIP and verify every expected member against its source.
            using (FileStream file = File.OpenRead(tempPath))
            using (ZipArchive archive = new ZipArchive(file, ZipArchiveMode.Read))
            using (SHA256 hash = SHA256.Create())
            {
                if (archive.Entries.Count != inputs.Count)
                    throw new IOException("Archive entry count mismatch.");

                foreach (ArchiveInput input in inputs)
                {
                    ZipArchiveEntry entry = archive.GetEntry(input.Name);
                    if (entry == null || entry.Length != input.Length)
                        throw new IOException("Archive entry missing or incorrect length: " + input.Name);

                    using (FileStream source = File.OpenRead(Path.Combine(directory, input.Name)))
                    using (Stream archived = entry.Open())
                    {
                        byte[] originalHash = hash.ComputeHash(source);
                        byte[] archivedHash = hash.ComputeHash(archived);
                        if (Convert.ToBase64String(originalHash) != Convert.ToBase64String(archivedHash))
                            throw new IOException("Archive entry content mismatch: " + input.Name);
                    }
                }
            }
        }

        private static ArchiveResult CreateArchive(string directory, List<ArchiveInput> inputs)
        {
            string id = Guid.NewGuid().ToString("N");
            string temp = ArchiveDirectoryName + "/." + ArchivePrefix + id + ".partial";
            string tempPath = Path.Combine(directory, temp);
            string filename = ArchivePrefix + DateTime.UtcNow.ToString(ArchiveStampFormat, Invariant) + ArchiveSuffix;
            string finalPath = Path.Combine(directory, ArchiveDirectoryName, filename);

            try
            {
                // Create and verify the ZIP before publishing it.
                CreateAndVerifyZip(directory, tempPath, inputs);
                foreach (ArchiveInput input in inputs)
                    if (!MatchesArchiveInput(directory, input))
                        throw new IOException("Source changed during archiving: " + input.Name);

                File.Move(tempPath, finalPath);
                return new ArchiveResult { ArchivePath = finalPath, Inputs = inputs };
            }
            catch (Exception exception)
            {
                try { File.Delete(tempPath); }
                catch (Exception cleanup) { return new ArchiveResult { Error = exception.Message + "; " + cleanup.Message }; }
                return new ArchiveResult { Error = exception.Message };
            }
        }

        private void AwaitArchive()
        {
            if (!archiveTask.IsCompleted)
            {
                archiveTimer = timer.Once(5f, () =>
                {
                    archiveTimer = null;
                    AwaitArchive();
                });
                return;
            }

            Task<ArchiveResult> completed = archiveTask;
            archiveTask = null;
            try
            {
                ArchiveResult result = completed.GetAwaiter().GetResult();
                if (result.Error != null)
                {
                    PrintError("Archive creation failed; source logs retained: " + result.Error);
                    return;
                }

                // Only the main thread can remove logs, after verification, a final
                // flush, and a fresh check of settings, cutoff and source metadata.
                if (settings.Master != 1 || settings.Archiving != 1 || !archiveCutoff.HasValue ||
                    !IsRegularFile(new FileInfo(result.ArchivePath)))
                    return;

                FlushPendingLogs();
                DateTime cutoff = archiveCutoff.Value;
                foreach (ArchiveInput input in result.Inputs)
                {
                    DateTime date;
                    if (TryLogDate(input.Name, out date) && date < cutoff &&
                        MatchesArchiveInput(logDirectory, input))
                        File.Delete(Path.Combine(logDirectory, input.Name));
                }

                Puts("Log archive created: " + Path.GetFileName(result.ArchivePath));
            }
            catch (Exception exception)
            {
                PrintError("Archive finalisation failed: " + exception.Message);
            }
        }

        private void ApplyArchiveRetention()
        {
            if (settings.ArchiveRetentionDays == 0)
                return;

            DateTime utc = DateTime.UtcNow;
            foreach (string path in Directory.EnumerateFiles(
                Path.Combine(logDirectory, ArchiveDirectoryName), ArchivePrefix + "*" + ArchiveSuffix))
            {
                FileInfo file = new FileInfo(path);
                string name = file.Name;
                // Accept only our own exact archive filename format.
                const int stampLength = 20; // YYYY-MM-DD_HH-mm-ssZ
                DateTime stamp;
                if (name.Length == ArchivePrefix.Length + stampLength + ArchiveSuffix.Length &&
                    DateTime.TryParseExact(name.Substring(ArchivePrefix.Length, stampLength),
                        ArchiveStampFormat, Invariant, DateTimeStyles.AssumeUniversal |
                        DateTimeStyles.AdjustToUniversal, out stamp) &&
                    IsRegularFile(file) &&
                    (utc - stamp).TotalDays >= settings.ArchiveRetentionDays)
                    file.Delete();
            }
        }

        // Only actual damage events, not weapon fire or projectile launches.
        // These hooks are observers: no return value and no changes to HitInfo.
        private void OnEntityTakeDamage(BaseCombatEntity entity, HitInfo info)
        {
            if (!MonitoringEnabled || entity == null || info == null ||
                info.damageTypes == null || !(info.damageTypes.Total() > 0f))
                return;

            BasePlayer victim = entity as BasePlayer;
            if (victim != null)
            {
                if (settings.LogPlayerHits == 1)
                    RecordPlayerEvent("player-hits", "HIT", victim, info);
                return;
            }

            if (settings.LogStructuralDamage == 1)
                RecordStructureEvent("structural-damage", "DAMAGE", entity, info);
        }

        private void OnPlayerWound(BasePlayer player, HitInfo info)
        {
            if (MonitoringEnabled && settings.LogPlayerDowned == 1 && info != null)
                RecordPlayerEvent("player-downed", "DOWNED", player, info);
        }

        // One death hook for both player deaths and structure destruction.
        private void OnEntityDeath(BaseCombatEntity entity, HitInfo info)
        {
            if (!MonitoringEnabled || entity == null || info == null)
                return;

            BasePlayer victim = entity as BasePlayer;
            if (victim != null)
            {
                if (settings.LogPlayerKills == 1)
                    RecordPlayerEvent("player-kills", "KILL", victim, info);
                return;
            }

            // Tool cupboard destruction has its own independent category.
            if (entity is BuildingPrivlidge)
            {
                if (settings.LogToolCupboardDestruction == 1)
                    RecordStructureEvent("tool-cupboard-destruction", "DESTROY", entity, info);
                return;
            }

            if (settings.LogStructuralDestruction == 1)
                RecordStructureEvent("structural-destruction", "DESTROY", entity, info);
        }

        // Only the standard single, double and garage doors are monitored.
        private static bool IsMonitoredDoor(Door door)
        {
            switch (door.ShortPrefabName)
            {
                case "door.hinged.wood":
                case "door.hinged.metal":
                case "door.hinged.toptier":
                case "door.double.hinged.wood":
                case "door.double.hinged.metal":
                case "door.double.hinged.toptier":
                case "wall.frame.garagedoor":
                    return true;
                default:
                    return false;
            }
        }

        // Slot deployment is observed after Rust has deployed the item.
        private void OnItemDeployed(Deployer deployer, BaseEntity target, BaseEntity deployed)
        {
            if (!MonitoringEnabled || deployer == null || target == null || deployed == null ||
                !(deployed is KeyLock || deployed is CodeLock))
                return;

            BuildingPrivlidge cupboard = target as BuildingPrivlidge;
            Door door = target as Door;
            string category;
            if (cupboard != null)
            {
                if (settings.LogToolCupboardLockPlacement != 1)
                    return;
                category = "tool-cupboard-lock-placement";
            }
            else
            {
                if (settings.LogDoorLockPlacement != 1 || door == null || !IsMonitoredDoor(door))
                    return;
                category = "door-lock-placement";
            }

            if (target.GetSlot(BaseEntity.Slot.Lock) != deployed)
                return;

            ulong owner = target.OwnerID;
            if (!IsSteamPlayerId(owner))
                return;

            BasePlayer player = deployer.GetOwnerPlayer();
            if (!IsHumanPlayer(player) || (ulong)player.userID == owner)
                return;

            DateTime utc = DateTime.UtcNow;
            Vector3 position = target.transform.position;
            BuildingPrivlidge privilege = cupboard != null ? cupboard : door.GetBuildingPrivilege();
            string record = "LOCK_PLACEMENT" +
                " player=" + Quote(player.displayName) +
                " player_id=" + ((ulong)player.userID).ToString(Invariant) +
                " owner_id=" + owner.ToString(Invariant) +
                " entity=" + Quote(target.ShortPrefabName) +
                " entity_pos=" + Position(position) +
                " grid=" + Quote(MapHelper.GridToString(MapHelper.PositionToGrid(position))) +
                " lock_type=" + Quote(deployed.ShortPrefabName) +
                " player_tc_authorised=" + (privilege == null ? "unknown" : (privilege.IsAuthed(player) ? "1" : "0"));

            QueueRecord(category, utc, record);
        }

        // Steam public individual account IDs, excluding the zero account ID.
        private static bool IsSteamPlayerId(ulong id)
        {
            const ulong first = 76561197960265728UL;
            return id > first && id <= first + uint.MaxValue;
        }

        private static bool IsHumanPlayer(BasePlayer player)
        {
            return player != null && !player.IsNpc && IsSteamPlayerId((ulong)player.userID);
        }

        // Use the game's own monument bounds, not guessed radii or custom zones.
        private static bool? OutsideMonuments(Vector3 position)
        {
            if (TerrainMeta.Path == null || TerrainMeta.Path.Monuments == null)
                return null;

            foreach (MonumentInfo monument in TerrainMeta.Path.Monuments)
            {
                if (monument != null && monument.IsInBounds(position))
                    return false;
            }

            return true;
        }

        private static bool IsQualifyingStructure(BaseCombatEntity entity)
        {
            if (entity is BuildingBlock || entity is Door || entity is BuildingPrivlidge)
                return true;

            // Player-owned structural attachments, not general deployables.
            string name = entity.ShortPrefabName;
            return !string.IsNullOrEmpty(name) &&
                (name.StartsWith("wall.window.bars.", StringComparison.Ordinal) ||
                 name.StartsWith("wall.window.glass", StringComparison.Ordinal) ||
                 name.StartsWith("wall.window.embrasure", StringComparison.Ordinal) ||
                 name.StartsWith("shutter.wood", StringComparison.Ordinal) ||
                 name.StartsWith("floor.ladder.hatch", StringComparison.Ordinal) ||
                 name.StartsWith("floor.triangle.ladder.hatch", StringComparison.Ordinal) ||
                 name.StartsWith("wall.frame.cell", StringComparison.Ordinal) ||
                 name.StartsWith("wall.frame.fence", StringComparison.Ordinal));
        }

        private void RecordPlayerEvent(string category, string action, BasePlayer victim, HitInfo info)
        {
            if (!IsHumanPlayer(victim))
                return;

            BasePlayer attacker = info.InitiatorPlayer;
            if (!IsHumanPlayer(attacker) || attacker.userID == victim.userID)
                return;

            Vector3 victimPosition = victim.transform.position;
            string monument = "not_checked";
            if (settings.MonumentFilter == 1)
            {
                bool? outside = OutsideMonuments(victimPosition);
                if (outside == false)
                    return;

                monument = outside == true ? "outside_native_bounds" : "unknown";
            }

            DateTime utc = DateTime.UtcNow;
            Vector3 attackerPosition = attacker.transform.position;
            string record = action +
                " attacker=" + Quote(attacker.displayName) +
                " attacker_id=" + ((ulong)attacker.userID).ToString(Invariant) +
                " attacker_pos=" + Position(attackerPosition) +
                " victim=" + Quote(victim.displayName) +
                " victim_id=" + ((ulong)victim.userID).ToString(Invariant) +
                " victim_pos=" + Position(victimPosition) +
                " grid=" + Quote(MapHelper.GridToString(MapHelper.PositionToGrid(victimPosition))) +
                " distance_m=" + Vector3.Distance(attackerPosition, victimPosition).ToString("F2", Invariant) +
                " monument=" + monument + DamageDetails(info);

            QueueRecord(category, utc, record);
        }

        private void RecordStructureEvent(string category, string action, BaseCombatEntity entity, HitInfo info)
        {
            ulong owner = entity.OwnerID;
            if (!IsSteamPlayerId(owner) || !IsQualifyingStructure(entity))
                return;

            BasePlayer attacker = info.InitiatorPlayer;
            if (!IsHumanPlayer(attacker) || (ulong)attacker.userID == owner)
                return;

            DateTime utc = DateTime.UtcNow;
            Vector3 attackerPosition = attacker.transform.position;
            Vector3 targetPosition = entity.transform.position;
            string record = action +
                " attacker=" + Quote(attacker.displayName) +
                " attacker_id=" + ((ulong)attacker.userID).ToString(Invariant) +
                " attacker_pos=" + Position(attackerPosition) +
                " owner_id=" + owner.ToString(Invariant) +
                " entity=" + Quote(entity.ShortPrefabName) +
                " entity_pos=" + Position(targetPosition) +
                " grid=" + Quote(MapHelper.GridToString(MapHelper.PositionToGrid(targetPosition))) +
                " distance_m=" + Vector3.Distance(attackerPosition, targetPosition).ToString("F2", Invariant) +
                DamageDetails(info);

            BuildingBlock block = entity as BuildingBlock;
            if (block != null)
                record += " grade=" + block.grade;

            BuildingPrivlidge cupboard = entity as BuildingPrivlidge;
            if (cupboard != null && category == "tool-cupboard-destruction")
            {
                BaseLock cupboardLock = cupboard.GetSlot(BaseEntity.Slot.Lock) as BaseLock;
                // A missing lock at death is not proof that the TC was unlocked.
                record += cupboardLock == null
                    ? " lock_type=none_observed locked=unknown"
                    : " lock_type=" + Quote(cupboardLock.ShortPrefabName) +
                      " locked=" + (cupboardLock.IsLocked() ? "1" : "0");

                record += " attacker_tc_authorised=" + (cupboard.IsAuthed(attacker) ? "1" : "0");
            }

            QueueRecord(category, utc, record);
        }

        private static string DamageDetails(HitInfo info)
        {
            string weapon = info.WeaponPrefab != null ? info.WeaponPrefab.ShortPrefabName
                : info.Weapon != null ? info.Weapon.ShortPrefabName : "unknown";
            string projectile = info.ProjectilePrefab != null ? info.ProjectilePrefab.name : "unknown";
            string source = info.Initiator != null ? info.Initiator.ShortPrefabName : "unknown";

            return " weapon=" + Quote(weapon) +
                " projectile=" + Quote(projectile) +
                " source=" + Quote(source) +
                " damage_type=" + (info.damageTypes == null ? "unknown" : info.damageTypes.GetMajorityDamageType().ToString()) +
                " damage_reported=" + (info.damageTypes == null ? "unknown" : info.damageTypes.Total().ToString("F2", Invariant));
        }

        private static string Position(Vector3 position)
        {
            return string.Format(Invariant, "({0:F2},{1:F2},{2:F2})", position.x, position.y, position.z);
        }

        // Keep names and prefab strings on one line without losing their content.
        private static string Quote(string value)
        {
            StringBuilder result = new StringBuilder();
            result.Append('"');
            foreach (char character in value ?? "")
            {
                if (character == '"' || character == '\\')
                    result.Append('\\').Append(character);
                else if (char.IsControl(character) || character == 0x2028 || character == 0x2029)
                    result.Append("\\u").Append(((int)character).ToString("X4", Invariant));
                else
                    result.Append(character);
            }
            return result.Append('"').ToString();
        }

        // Timestamp and choose the daily file at event time, not at flush time.
        private void QueueRecord(string category, DateTime utc, string record)
        {
            DateTime local = TimeZoneInfo.ConvertTimeFromUtc(utc, timeZone);
            string path = Path.Combine(logDirectory,
                category + "-" + local.ToString(DateFormat, Invariant) + ".log");
            string line = local.ToString(TimestampFormat, Invariant) + " " + record;

            List<string> lines;
            if (!pendingLogs.TryGetValue(path, out lines))
            {
                lines = new List<string>();
                pendingLogs.Add(path, lines);
            }

            lines.Add(line);
            pendingCount++;
            pendingChars += line.Length + 1;

            // Bound the buffer; no repeating timer when there are no events.
            if (pendingCount >= MaxPendingRecords || pendingChars >= MaxPendingChars)
            {
                FlushPendingLogs();
            }
            else if (flushTimer == null)
            {
                flushTimer = timer.Once(FlushDelaySeconds, () =>
                {
                    flushTimer = null;
                    FlushPendingLogs();
                });
            }
        }

        private void FlushPendingLogs()
        {
            if (flushTimer != null)
            {
                flushTimer.Destroy();
                flushTimer = null;
            }

            foreach (KeyValuePair<string, List<string>> batch in pendingLogs)
            {
                try
                {
                    File.AppendAllLines(batch.Key, batch.Value, LogEncoding);
                }
                catch (Exception exception)
                {
                    // No unbounded retries, silent loss or duplicate replay.
                    PrintError("Unable to write " + Path.GetFileName(batch.Key) +
                        " (" + batch.Value.Count.ToString(Invariant) +
                        " records may be lost or partially written): " + exception.Message);
                }
            }

            pendingLogs.Clear();
            pendingCount = 0;
            pendingChars = 0;
        }

        private void OnServerSave()
        {
            FlushPendingLogs();
        }

        private void Unload()
        {
            if (automationTimer != null)
                automationTimer.Destroy();
            if (archiveTimer != null)
                archiveTimer.Destroy();

            // An in-flight worker may finish its archive, but cannot remove originals.
            FlushPendingLogs();
        }

        private void WriteTimeZoneChange(string previousZone)
        {
            if (string.IsNullOrEmpty(logDirectory))
            {
                PrintError("Cannot record time zone change: log directory was not initialised.");
                return;
            }

            try
            {
                // Capture one time for both the log filename and the record.
                DateTime local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, timeZone);
                string path = Path.Combine(logDirectory,
                    "timezone-changes-" + local.ToString(DateFormat, Invariant) + ".log");
                string line = local.ToString(TimestampFormat, Invariant) +
                    " TIMEZONE previous=" + previousZone + " current=" + settings.TimeZone + "\n";

                File.AppendAllText(path, line, LogEncoding);
            }
            catch (Exception exception)
            {
                // Report only failures relating to our own operation.
                PrintError("Unable to write time zone change: " + exception.Message);
            }
        }
    }
}

// # F3F0 
// # 14N4<3:*
