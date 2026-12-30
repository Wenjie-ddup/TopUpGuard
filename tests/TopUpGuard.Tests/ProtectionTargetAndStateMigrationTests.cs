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
    public sealed class ProtectionTargetAndStateMigrationTests : IDisposable
    {
        private readonly List<string> _dirs = new List<string>();

        [Fact]
        public void ProtectionTarget_ValueEqualityAndCloneAreIndependent()
        {
            var a = new ProtectionTarget { Kind = "range", StartPercent = 50, StopPercent = 80 };
            var b = new ProtectionTarget { Kind = "range", StartPercent = 50, StopPercent = 80 };

            Assert.True(a.Equals(b));
            Assert.Equal(a, b);
            Assert.Equal(a.GetHashCode(), b.GetHashCode());
            Assert.False(a.Equals((object)null));
            Assert.False(a.Equals((ProtectionTarget)null));

            var m1 = new ProtectionTarget { Kind = "mode", OptionId = "Storage" };
            var m2 = new ProtectionTarget { Kind = "mode", OptionId = "storage" };
            Assert.True(m1.Equals(m2));
            Assert.Equal(m1.GetHashCode(), m2.GetHashCode());

            var kindCaseDifferent = new ProtectionTarget { Kind = "Range", StartPercent = 50, StopPercent = 80 };
            Assert.False(a.Equals(kindCaseDifferent));

            var stopDifferent = new ProtectionTarget { Kind = "range", StartPercent = 50, StopPercent = 85 };
            Assert.False(a.Equals(stopDifferent));

            var clone = a.Clone();
            Assert.True(a.Equals(clone));
            Assert.NotSame(a, clone);
            clone.StartPercent = 99;
            Assert.Equal(50, a.StartPercent);
            Assert.Equal(99, clone.StartPercent);

            Assert.True(new ProtectionTarget().Equals(new ProtectionTarget()));
        }

        [Fact]
        public void ControlModels_ExposeExpectedDefaultsAndProperties()
        {
            var props = typeof(ChargeSnapshot).GetProperties();
            Assert.Equal(14, props.Length);
            Assert.All(props, p => Assert.True(p.CanRead && p.CanWrite));

            var snap = new ChargeSnapshot
            {
                CurrentTarget = new ProtectionTarget { Kind = "mode", OptionId = "Storage" },
                ReadbackReliability = ReadbackReliability.VerifiedReadback,
                BlockWritesForUnknownState = true,
                IsPendingReboot = true,
                ActiveOptionId = "Storage",
                Percent = 76,
                IsAcOnline = true,
                IsChargingNow = false,
                CycleCount = 120,
                TemperatureC = 31,
                VoltageMv = 12050,
                DesignCapacityMWh = 60000,
                FullChargeCapacityMWh = 54000,
                PowerWatts = 45.5
            };

            Assert.Equal("Storage", snap.CurrentTarget.OptionId);
            Assert.Equal(ReadbackReliability.VerifiedReadback, snap.ReadbackReliability);
            Assert.True(snap.BlockWritesForUnknownState);
            Assert.True(snap.IsPendingReboot);
            Assert.Equal("Storage", snap.ActiveOptionId);
            Assert.Equal(76, snap.Percent);
            Assert.True(snap.IsAcOnline.HasValue && snap.IsAcOnline.Value);
            Assert.False(snap.IsChargingNow.HasValue && snap.IsChargingNow.Value);
            Assert.Equal(120, snap.CycleCount);
            Assert.Equal(31, snap.TemperatureC);
            Assert.Equal(12050, snap.VoltageMv);
            Assert.Equal(60000, snap.DesignCapacityMWh);
            Assert.Equal(54000, snap.FullChargeCapacityMWh);
            Assert.Equal(45.5, snap.PowerWatts);

            var fresh = new ChargeSnapshot();
            Assert.Null(fresh.CurrentTarget);
            Assert.Equal(ReadbackReliability.None, fresh.ReadbackReliability);
            Assert.False(fresh.BlockWritesForUnknownState);
            Assert.False(fresh.IsPendingReboot);

            var opt = new LimitOption
            {
                RegionId = "opt-0",
                Id = "stop:80",
                Title = "80%",
                Subtitle = "limit",
                IconKey = "leaf",
                Target = new ProtectionTarget { Kind = "stop", StopPercent = 80 }
            };
            Assert.Equal("opt-0", opt.RegionId);
            Assert.Equal("stop:80", opt.Id);
            Assert.Equal("80%", opt.Title);
            Assert.Equal("limit", opt.Subtitle);
            Assert.Equal("leaf", opt.IconKey);
            Assert.Equal(80, opt.Target.StopPercent);

            var apply = new ApplyResult();
            Assert.Equal(ApplyStatus.Applied, apply.Status);
            Assert.False(apply.IsReadbackCacheOnly);
            apply.Status = ApplyStatus.PendingReboot;
            apply.IsReadbackCacheOnly = true;
            Assert.Equal(ApplyStatus.PendingReboot, apply.Status);
            Assert.True(apply.IsReadbackCacheOnly);

            Assert.Equal(LimitControlStyle.VendorModes, (LimitControlStyle)0);
            Assert.Equal(LimitControlStyle.OptionPills, (LimitControlStyle)1);
            Assert.Equal(LimitControlStyle.ChargeRange, (LimitControlStyle)2);
            Assert.Equal(SupportLevel.Verified, (SupportLevel)0);
            Assert.Equal(SupportLevel.Experimental, (SupportLevel)1);
            Assert.Equal(SupportLevel.ReadOnly, (SupportLevel)2);
            Assert.Equal(ReadbackReliability.VerifiedReadback, (ReadbackReliability)0);
            Assert.Equal(ReadbackReliability.CacheOnlyReadback, (ReadbackReliability)1);
        }

        [Fact]
        public void SaveLoad_RoundTripsProtectionTargetAndLanguagePreference()
        {
            var file = NextFile();
            var now = new DateTimeOffset(2026, 12, 30, 8, 0, 0, TimeSpan.Zero);
            var original = new PolicyState
            {
                DefaultMode = ChargeMode.Conservation,
                DefaultProtection = new ProtectionTarget { Kind = "range", StartPercent = 50, StopPercent = 80 },
                LanguagePreference = "en-US",
                TemporarySession = new TemporaryTopUpSession
                {
                    StartedUtc = now,
                    DeadlineUtc = now.AddHours(2),
                    RestoreTargetSnapshot = new ProtectionTarget { Kind = "stop", StopPercent = 80 }
                }
            };

            var store = new StateStore(file);
            store.Save(original);
            var loaded = store.Load();

            Assert.Equal("en-US", loaded.LanguagePreference);
            Assert.NotNull(loaded.DefaultProtection);
            Assert.Equal("range", loaded.DefaultProtection.Kind);
            Assert.Equal(50, loaded.DefaultProtection.StartPercent);
            Assert.Equal(80, loaded.DefaultProtection.StopPercent);
            Assert.True(original.DefaultProtection.Equals(loaded.DefaultProtection));

            Assert.NotNull(loaded.TemporarySession);
            Assert.NotNull(loaded.TemporarySession.RestoreTargetSnapshot);
            Assert.Equal("stop", loaded.TemporarySession.RestoreTargetSnapshot.Kind);
            Assert.Equal(80, loaded.TemporarySession.RestoreTargetSnapshot.StopPercent);
            Assert.True(original.TemporarySession.RestoreTargetSnapshot.Equals(loaded.TemporarySession.RestoreTargetSnapshot));
        }

        [Fact]
        public void Load_LegacyPolicyWithDefaultModeOnly_MigratesDefaultProtectionAndSessionSnapshot()
        {
            var now = new DateTimeOffset(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);
            var cases = new[]
            {
                new { Mode = ChargeMode.Normal, RawMode = 0, ExpectedOption = "Normal" },
                new { Mode = ChargeMode.Conservation, RawMode = 1, ExpectedOption = "Storage" },
                new { Mode = ChargeMode.RapidCharge, RawMode = 2, ExpectedOption = "Quick" }
            };

            foreach (var c in cases)
            {
                var file = NextFile();
                var store = new StateStore(file);
                store.Save(new PolicyState
                {
                    HasUserPreference = true,
                    DefaultMode = c.Mode,
                    DefaultProtection = null,
                    TemporarySession = new TemporaryTopUpSession
                    {
                        StartedUtc = now,
                        DeadlineUtc = now.AddHours(2),
                        RestoreTargetSnapshot = null
                    }
                });

                var raw = File.ReadAllText(file);
                Assert.Contains("\"DefaultProtection\":null,", raw);
                raw = Regex.Replace(raw, "\"DefaultProtection\":null,", string.Empty);
                raw = Regex.Replace(raw, ",\"LanguagePreference\":\"[^\"]*\"", string.Empty);
                raw = Regex.Replace(raw, ",\"RestoreTargetSnapshot\":null", string.Empty);
                Assert.DoesNotContain("DefaultProtection", raw);
                Assert.DoesNotContain("LanguagePreference", raw);
                Assert.DoesNotContain("RestoreTargetSnapshot", raw);
                File.WriteAllText(file, raw);

                var loaded = store.Load();

                Assert.Equal(c.RawMode, (int)c.Mode);
                Assert.Equal("auto", loaded.LanguagePreference);
                Assert.NotNull(loaded.DefaultProtection);
                Assert.Equal("mode", loaded.DefaultProtection.Kind);
                Assert.Equal(c.ExpectedOption, loaded.DefaultProtection.OptionId);
                Assert.NotNull(loaded.TemporarySession);
                Assert.NotNull(loaded.TemporarySession.RestoreTargetSnapshot);
                Assert.True(loaded.TemporarySession.RestoreTargetSnapshot.Equals(loaded.DefaultProtection));
                Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(file), "*.corrupt-*.bak"));
            }
        }

        [Fact]
        public void Load_InvalidLanguagePreference_SanitizesToAuto()
        {
            var file = NextFile();
            var store = new StateStore(file);

            foreach (var invalidJson in new[] { "\"klingon\"", "null", "\"zh-TW\"" })
            {
                store.Save(new PolicyState { LanguagePreference = "auto" });
                var raw = File.ReadAllText(file);
                var replaced = Regex.Replace(raw, "\"LanguagePreference\":\\s*(?:\"[^\"]*\"|null)", "\"LanguagePreference\":" + invalidJson);
                Assert.NotEqual(raw, replaced);
                File.WriteAllText(file, replaced);

                Assert.Equal("auto", store.Load().LanguagePreference);
                Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(file), "*.corrupt-*.bak"));
            }

            store.Save(new PolicyState { LanguagePreference = "zh-CN" });
            Assert.Equal("zh-CN", store.Load().LanguagePreference);
            store.Save(new PolicyState { LanguagePreference = "en-US" });
            Assert.Equal("en-US", store.Load().LanguagePreference);
        }

        [Fact]
        public void LegacySessionWithoutSnapshot_MigratesRestoreTargetToDefaultProtection()
        {
            var file = NextFile();
            var now = new DateTimeOffset(2026, 12, 30, 10, 0, 0, TimeSpan.Zero);
            var store = new StateStore(file);
            store.Save(new PolicyState
            {
                DefaultMode = ChargeMode.Normal,
                DefaultProtection = new ProtectionTarget { Kind = "range", StartPercent = 55, StopPercent = 85 },
                TemporarySession = new TemporaryTopUpSession
                {
                    StartedUtc = now,
                    DeadlineUtc = now.AddHours(1),
                    RestoreTargetSnapshot = null
                }
            });

            var raw = File.ReadAllText(file);
            Assert.Contains(",\"RestoreTargetSnapshot\":null", raw);
            raw = Regex.Replace(raw, ",\"RestoreTargetSnapshot\":null", string.Empty);
            File.WriteAllText(file, raw);

            var loaded = store.Load();
            Assert.NotNull(loaded.DefaultProtection);
            Assert.Equal("range", loaded.DefaultProtection.Kind);
            Assert.Equal(55, loaded.DefaultProtection.StartPercent);
            Assert.Equal(85, loaded.DefaultProtection.StopPercent);
            Assert.NotNull(loaded.TemporarySession);
            Assert.NotNull(loaded.TemporarySession.RestoreTargetSnapshot);
            Assert.True(loaded.TemporarySession.RestoreTargetSnapshot.Equals(loaded.DefaultProtection));
            Assert.NotSame(loaded.DefaultProtection, loaded.TemporarySession.RestoreTargetSnapshot);

            loaded.TemporarySession.RestoreTargetSnapshot.StopPercent = 60;
            Assert.Equal(85, loaded.DefaultProtection.StopPercent);
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(file), "*.corrupt-*.bak"));
        }

        [Fact]
        public void Load_MalformedDefaultProtection_SanitizesOrClampsWithoutCorruptBackup()
        {
            var storeCases = new[]
            {
                new { Default = new ProtectionTarget { Kind = "bogus", OptionId = "X" }, Mode = ChargeMode.Conservation },
                new { Default = new ProtectionTarget { Kind = "mode", OptionId = "" }, Mode = ChargeMode.Normal },
                new { Default = new ProtectionTarget { Kind = "stop", StopPercent = null }, Mode = ChargeMode.RapidCharge },
                new { Default = new ProtectionTarget { Kind = "range", StartPercent = null, StopPercent = 80 }, Mode = ChargeMode.Conservation },
                new { Default = new ProtectionTarget { Kind = "range", StartPercent = 90, StopPercent = 80 }, Mode = ChargeMode.Normal },
                new { Default = new ProtectionTarget { Kind = "range", StartPercent = 85, StopPercent = 85 }, Mode = ChargeMode.RapidCharge },
                new { Default = new ProtectionTarget { Kind = null }, Mode = ChargeMode.Conservation }
            };

            foreach (var c in storeCases)
            {
                var file = NextFile();
                var store = new StateStore(file);
                store.Save(new PolicyState { HasUserPreference = true, DefaultMode = c.Mode, DefaultProtection = c.Default });

                var loaded = store.Load();

                Assert.NotNull(loaded.DefaultProtection);
                Assert.True(loaded.DefaultProtection.Kind == "mode" || loaded.DefaultProtection.Kind == "range" || loaded.DefaultProtection.Kind == "stop");
                Assert.Equal(c.Mode == ChargeMode.RapidCharge ? "Quick" : (c.Mode == ChargeMode.Normal ? "Normal" : "Storage"), loaded.DefaultProtection.OptionId);
                Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(file), "*.corrupt-*.bak"));
                Assert.True(File.Exists(file));
            }

            var clampFile = NextFile();
            var clampStore = new StateStore(clampFile);
            clampStore.Save(new PolicyState
            {
                DefaultMode = ChargeMode.Conservation,
                DefaultProtection = new ProtectionTarget { Kind = "range", StartPercent = 10, StopPercent = 85 }
            });
            var clamped = clampStore.Load();
            Assert.NotNull(clamped.DefaultProtection);
            Assert.Equal("range", clamped.DefaultProtection.Kind);
            Assert.Equal(20, clamped.DefaultProtection.StartPercent);
            Assert.Equal(85, clamped.DefaultProtection.StopPercent);
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(clampFile), "*.corrupt-*.bak"));

            var negativeClampStore = new StateStore(NextFile());
            negativeClampStore.Save(new PolicyState
            {
                DefaultProtection = new ProtectionTarget { Kind = "range", StartPercent = -5, StopPercent = 180 }
            });
            var clamped2 = negativeClampStore.Load();
            Assert.Equal("range", clamped2.DefaultProtection.Kind);
            Assert.Equal(20, clamped2.DefaultProtection.StartPercent);
            Assert.Equal(100, clamped2.DefaultProtection.StopPercent);
        }

        [Fact]
        public void CopyLegacyStateIfNeeded_CopiesOnlyWhenTargetMissing_CreatesDirectoryAndHandlesCorruptSource()
        {
            var method = typeof(StateStore).GetMethod("CopyLegacyStateIfNeeded");
            Assert.NotNull(method);
            var parameters = method.GetParameters();
            Assert.Equal(2, parameters.Length);
            Assert.Equal("newFilePath", parameters[0].Name);
            Assert.Equal("legacyFilePath", parameters[1].Name);
            Assert.True(parameters[1].HasDefaultValue);
            Assert.Null(parameters[1].DefaultValue);

            var root = Path.Combine(Path.GetTempPath(), "TopUpGuardCopyTests", Guid.NewGuid().ToString("N"));
            _dirs.Add(root);
            Directory.CreateDirectory(root);

            var legacyDir = Path.Combine(root, "legacy");
            Directory.CreateDirectory(legacyDir);
            var legacyPath = Path.Combine(legacyDir, "state.json");
            const string legacyContent = "{\"DefaultMode\":\"Conservation\",\"HasUserPreference\":true}";
            File.WriteAllText(legacyPath, legacyContent);

            var newPath = Path.Combine(root, "new", "nested", "state.json");
            Assert.False(File.Exists(Path.GetDirectoryName(newPath)));

            Assert.True(StateStore.CopyLegacyStateIfNeeded(newPath, legacyPath));
            Assert.True(File.Exists(newPath));
            Assert.Equal(legacyContent, File.ReadAllText(newPath));

            File.WriteAllText(legacyPath, "changed legacy content");
            Assert.False(StateStore.CopyLegacyStateIfNeeded(newPath, legacyPath));
            Assert.Equal(legacyContent, File.ReadAllText(newPath));

            var missingNew = Path.Combine(root, "missing-target", "state.json");
            Assert.False(StateStore.CopyLegacyStateIfNeeded(missingNew, Path.Combine(root, "no-such-legacy.json")));
            Assert.False(File.Exists(missingNew));
            Assert.False(Directory.Exists(Path.GetDirectoryName(missingNew)));

            var corruptLegacy = Path.Combine(legacyDir, "corrupt.json");
            const string broken = "{\"Version\":1,\"Default";
            File.WriteAllText(corruptLegacy, broken);
            var corruptNew = Path.Combine(root, "corrupt-target", "state.json");

            Assert.True(StateStore.CopyLegacyStateIfNeeded(corruptNew, corruptLegacy));
            Assert.Equal(broken, File.ReadAllText(corruptNew));

            var loaded = new StateStore(corruptNew).Load();
            Assert.NotNull(loaded);
            Assert.Equal(1, loaded.Version);
            Assert.False(loaded.HasUserPreference);
            Assert.Equal(ChargeMode.Conservation, loaded.DefaultMode);
            Assert.Equal("auto", loaded.LanguagePreference);
            Assert.Null(loaded.TemporarySession);

            var backups = Directory.GetFiles(Path.GetDirectoryName(corruptNew), "state.json.corrupt-*.bak");
            Assert.Single(backups);
            Assert.Equal(broken, File.ReadAllText(backups[0]));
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
            var dir = Path.Combine(Path.GetTempPath(), "TopUpGuardMigrationTests", Guid.NewGuid().ToString("N"));
            _dirs.Add(dir);
            return Path.Combine(dir, "state.json");
        }
    }
}
