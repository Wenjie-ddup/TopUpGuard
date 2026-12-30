using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using TopUpGuard.Battery;
using TopUpGuard.Control;
using TopUpGuard.Policy;
using Xunit;

namespace TopUpGuard.Tests
{
    public sealed class StateStoreTests : IDisposable
    {
        private readonly List<string> _dirs = new List<string>();

        [Fact]
        public void DefaultFilePath_IsAppDataTopUpGuardStateJson_WithoutWritingDisk()
        {
            var expected = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "TopUpGuard",
                "state.json");
            var store = new StateStore();
            Assert.Equal(expected, store.FilePath);
            Assert.Contains("TopUpGuard", store.FilePath);
            Assert.DoesNotContain("BatteryCare", store.FilePath);
        }

        [Fact]
        public void SaveThenLoad_RoundTripsAllFields()
        {
            var file = NextFile();
            var now = new DateTimeOffset(2026, 12, 22, 5, 0, 0, TimeSpan.Zero);
            var original = new PolicyState
            {
                Version = 1,
                HasUserPreference = true,
                DefaultMode = ChargeMode.Normal,
                DefaultProtection = new ProtectionTarget { Kind = "range", StartPercent = 50, StopPercent = 80 },
                LanguagePreference = "zh-CN",
                UpdatedAtUtc = now.AddMinutes(-5),
                TemporarySession = new TemporaryTopUpSession
                {
                    StartedUtc = now,
                    DeadlineUtc = now.AddHours(3),
                    RestoreOnFull = false,
                    RestoreOnUnplug = true,
                    RestoreTargetSnapshot = new ProtectionTarget { Kind = "mode", OptionId = "Storage" }
                }
            };

            new StateStore(file).Save(original);
            var loaded = new StateStore(file).Load();

            Assert.Equal(original.Version, loaded.Version);
            Assert.True(loaded.HasUserPreference);
            Assert.Equal(ChargeMode.Normal, loaded.DefaultMode);
            Assert.Equal(original.UpdatedAtUtc, loaded.UpdatedAtUtc);
            Assert.NotNull(loaded.TemporarySession);
            Assert.Equal(original.TemporarySession.StartedUtc, loaded.TemporarySession.StartedUtc);
            Assert.Equal(original.TemporarySession.DeadlineUtc, loaded.TemporarySession.DeadlineUtc);
            Assert.False(loaded.TemporarySession.RestoreOnFull);
            Assert.True(loaded.TemporarySession.RestoreOnUnplug);
            Assert.Equal("zh-CN", loaded.LanguagePreference);
            Assert.NotNull(loaded.DefaultProtection);
            Assert.True(original.DefaultProtection.Equals(loaded.DefaultProtection));
            Assert.NotNull(loaded.TemporarySession.RestoreTargetSnapshot);
            Assert.True(original.TemporarySession.RestoreTargetSnapshot.Equals(loaded.TemporarySession.RestoreTargetSnapshot));
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(file), "*.tmp"));
        }

        [Fact]
        public void Load_MissingFile_ReturnsFreshDefaultsWithoutCreatingFile()
        {
            var file = NextFile();
            var loaded = new StateStore(file).Load();

            Assert.False(loaded.HasUserPreference);
            Assert.Equal(ChargeMode.Conservation, loaded.DefaultMode);
            Assert.Null(loaded.TemporarySession);
            Assert.Equal(1, loaded.Version);
            Assert.False(File.Exists(file));
        }

        [Fact]
        public void Load_CorruptJson_BacksUpAndReturnsSafeDefaults()
        {
            var file = NextFile();
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            const string broken = "{\"Version\":1,\"Default";
            File.WriteAllText(file, broken);

            var loaded = new StateStore(file).Load();

            Assert.False(loaded.HasUserPreference);
            Assert.Equal(ChargeMode.Conservation, loaded.DefaultMode);
            Assert.Null(loaded.TemporarySession);

            var backups = Directory.GetFiles(Path.GetDirectoryName(file), "state.json.corrupt-*.bak");
            Assert.Single(backups);
            Assert.Equal(broken, File.ReadAllText(backups[0]));
        }

        [Fact]
        public void Load_InvalidValues_Sanitized()
        {
            var file = NextFile();
            var now = new DateTimeOffset(2026, 12, 22, 5, 0, 0, TimeSpan.Zero);
            var state = new PolicyState
            {
                HasUserPreference = true,
                DefaultMode = ChargeMode.Conservation,
                TemporarySession = new TemporaryTopUpSession
                {
                    StartedUtc = now,
                    DeadlineUtc = default(DateTimeOffset)
                }
            };

            var store = new StateStore(file);
            store.Save(state);
            var raw = File.ReadAllText(file);
            var replaced = Regex.Replace(raw, "(\"DefaultMode\":\\s*)(?:\"[^\"]*\"|\\d+)", "${1}999");
            Assert.NotEqual(raw, replaced);
            File.WriteAllText(file, replaced);

            var loaded = store.Load();
            Assert.Equal(ChargeMode.Conservation, loaded.DefaultMode);
            Assert.Null(loaded.TemporarySession);
        }

        [Fact]
        public void Load_LiteralJsonNull_BacksUpAndReturnsSafeDefaults()
        {
            var file = NextFile();
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, "null");

            var loaded = new StateStore(file).Load();

            Assert.Equal(1, loaded.Version);
            Assert.Equal("dark", loaded.ThemeName);
            Assert.Equal(120, loaded.TopUpDurationMinutes);
            Assert.True(loaded.DefaultRestoreOnFull);
            Assert.True(loaded.DefaultRestoreOnUnplug);

            var backups = Directory.GetFiles(Path.GetDirectoryName(file), "state.json.corrupt-*.bak");
            Assert.Single(backups);
            Assert.Equal("null", File.ReadAllText(backups[0]));
        }

        [Fact]
        public void SaveThenLoad_RoundTripsUiPreferences()
        {
            var file = NextFile();
            var state = new PolicyState
            {
                ThemeName = "light",
                TopUpDurationMinutes = 60,
                DefaultRestoreOnFull = false,
                DefaultRestoreOnUnplug = false
            };

            new StateStore(file).Save(state);
            var loaded = new StateStore(file).Load();

            Assert.Equal("light", loaded.ThemeName);
            Assert.Equal(60, loaded.TopUpDurationMinutes);
            Assert.False(loaded.DefaultRestoreOnFull);
            Assert.False(loaded.DefaultRestoreOnUnplug);
            Assert.Equal("auto", loaded.LanguagePreference);
            Assert.NotNull(loaded.DefaultProtection);
            Assert.Equal("mode", loaded.DefaultProtection.Kind);
            Assert.Equal("Storage", loaded.DefaultProtection.OptionId);
        }

        [Fact]
        public void Load_SanitizesInvalidPreferencesAndVersion()
        {
            var file = NextFile();
            var store = new StateStore(file);
            store.Save(new PolicyState());
            var raw = File.ReadAllText(file);
            raw = Regex.Replace(raw, "(\"Version\":\\s*)\\d+", "${1}99");
            raw = Regex.Replace(raw, "(\"ThemeName\":\\s*)\"[^\"]*\"", "${1}\"bad\"");
            raw = Regex.Replace(raw, "(\"TopUpDurationMinutes\":\\s*)\\d+", "${1}9999");
            File.WriteAllText(file, raw);

            var loaded = store.Load();
            Assert.Equal(1, loaded.Version);
            Assert.Equal("dark", loaded.ThemeName);
            Assert.Equal(120, loaded.TopUpDurationMinutes);
        }

        [Fact]
        public void Load_LegacyJsonWithoutNewFields_UsesSafeDefaults()
        {
            var file = NextFile();
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, "{\"DefaultMode\":\"Conservation\",\"HasUserPreference\":true}");

            var loaded = new StateStore(file).Load();
            Assert.True(loaded.DefaultRestoreOnFull);
            Assert.True(loaded.DefaultRestoreOnUnplug);
            Assert.Equal("dark", loaded.ThemeName);
            Assert.Equal(120, loaded.TopUpDurationMinutes);
        }

        public void Dispose()
        {
            foreach (var dir in _dirs)
            {
                try
                {
                    if (Directory.Exists(dir))
                    {
                        Directory.Delete(dir, true);
                    }
                }
                catch
                {
                }
            }
        }

        private string NextFile()
        {
            var dir = Path.Combine(Path.GetTempPath(), "BatteryCareTests", Guid.NewGuid().ToString("N"));
            _dirs.Add(dir);
            return Path.Combine(dir, "state.json");
        }
    }
}
