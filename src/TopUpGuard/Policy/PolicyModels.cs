using System;
using TopUpGuard.Battery;
using TopUpGuard.Control;

namespace TopUpGuard.Policy
{
    public sealed class TemporaryTopUpSession
    {
        public DateTimeOffset StartedUtc { get; set; }
        public DateTimeOffset DeadlineUtc { get; set; }
        public bool RestoreOnFull { get; set; } = true;
        public bool RestoreOnUnplug { get; set; } = true;
        public ProtectionTarget RestoreTargetSnapshot { get; set; }
    }

    public sealed class PolicyState
    {
        public int Version { get; set; } = 1;
        public bool HasUserPreference { get; set; }
        public ChargeMode DefaultMode { get; set; } = ChargeMode.Conservation;
        public ProtectionTarget DefaultProtection { get; set; }
        public string LanguagePreference { get; set; } = "auto";
        public TemporaryTopUpSession TemporarySession { get; set; }
        public DateTimeOffset UpdatedAtUtc { get; set; }
        public string ThemeName { get; set; } = "dark";
        public int TopUpDurationMinutes { get; set; } = 120;
        public bool DefaultRestoreOnFull { get; set; } = true;
        public bool DefaultRestoreOnUnplug { get; set; } = true;
        public bool RespectExternalModeChange { get; set; }
    }

    public sealed class PolicyDecision
    {
        public ProtectionTarget Target { get; set; }
        public string Reason { get; set; } = string.Empty;
        public bool StateChanged { get; set; }
    }
}
