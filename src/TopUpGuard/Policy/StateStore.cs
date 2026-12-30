using System;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Threading;

namespace TopUpGuard.Policy
{
    public sealed class StateStore
    {
        private readonly DataContractJsonSerializer _serializer = new DataContractJsonSerializer(typeof(PolicyState));

        public StateStore(string filePath = null)
        {
            FilePath = filePath ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "BatteryCare",
                "state.json");
        }

        public string FilePath { get; private set; }

        public PolicyState Load()
        {
            if (!File.Exists(FilePath))
            {
                return new PolicyState();
            }

            try
            {
                var loaded = ReadFromDisk();
                if (loaded == null)
                {
                    BackupCorruptFile();
                    return new PolicyState();
                }
                return Sanitize(loaded);
            }
            catch (Exception firstEx)
            {
                if (ContainsIoException(firstEx))
                {
                    try
                    {
                        Thread.Sleep(50);
                        var retried = ReadFromDisk();
                        if (retried == null)
                        {
                            BackupCorruptFile();
                            return new PolicyState();
                        }
                        return Sanitize(retried);
                    }
                    catch (Exception retryEx)
                    {
                        if (!ContainsIoException(retryEx))
                        {
                            BackupCorruptFile();
                        }
                        return new PolicyState();
                    }
                }

                BackupCorruptFile();
                return new PolicyState();
            }
        }

        public void Save(PolicyState state)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));

            var directory = Path.GetDirectoryName(Path.GetFullPath(FilePath));
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var tempPath = FilePath + ".tmp";
            try
            {
                using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    _serializer.WriteObject(stream, state);
                    stream.Flush();
                }

                if (File.Exists(FilePath))
                {
                    try
                    {
                        File.Replace(tempPath, FilePath, null);
                    }
                    catch (Exception ex)
                    {
                        if (ex is IOException || ex is PlatformNotSupportedException || ex is UnauthorizedAccessException)
                        {
                            File.Copy(tempPath, FilePath, true);
                            File.Delete(tempPath);
                        }
                        else
                        {
                            throw;
                        }
                    }
                }
                else
                {
                    File.Move(tempPath, FilePath);
                }
            }
            finally
            {
                try
                {
                    if (File.Exists(tempPath))
                    {
                        File.Delete(tempPath);
                    }
                }
                catch
                {
                }
            }
        }

        private PolicyState ReadFromDisk()
        {
            using (var stream = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                return _serializer.ReadObject(stream) as PolicyState;
            }
        }

        private static PolicyState Sanitize(PolicyState state)
        {
            if (state == null)
            {
                return new PolicyState();
            }

            state.Version = 1;
            state.DefaultMode = PolicyEngine.SanitizeDefaultMode(state.DefaultMode);
            if (state.ThemeName != "dark" && state.ThemeName != "light")
            {
                state.ThemeName = "dark";
            }
            if (state.TopUpDurationMinutes != 60 && state.TopUpDurationMinutes != 120 && state.TopUpDurationMinutes != 180)
            {
                state.TopUpDurationMinutes = 120;
            }
            var session = state.TemporarySession;
            if (session != null && (session.DeadlineUtc == default(DateTimeOffset) || session.DeadlineUtc <= session.StartedUtc))
            {
                state.TemporarySession = null;
            }

            return state;
        }

        private void BackupCorruptFile()
        {
            try
            {
                if (!File.Exists(FilePath))
                {
                    return;
                }

                var stamp = DateTimeOffset.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
                var backupPath = FilePath + ".corrupt-" + stamp + ".bak";
                if (File.Exists(backupPath))
                {
                    backupPath = FilePath + ".corrupt-" + stamp + "-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".bak";
                }

                File.Move(FilePath, backupPath);
            }
            catch
            {
            }
        }

        private static bool ContainsIoException(Exception ex)
        {
            while (ex != null)
            {
                if (ex is IOException)
                {
                    return true;
                }
                ex = ex.InnerException;
            }
            return false;
        }
    }
}
