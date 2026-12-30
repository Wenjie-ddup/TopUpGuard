using System;

namespace TopUpGuard.Control
{
    public enum LimitControlStyle
    {
        VendorModes,
        OptionPills,
        ChargeRange
    }

    public enum SupportLevel
    {
        Verified,
        Experimental,
        ReadOnly
    }

    public enum ReadbackReliability
    {
        VerifiedReadback,
        CacheOnlyReadback,
        None
    }

    public enum ApplyStatus
    {
        Applied,
        PendingReboot
    }

    public sealed class ProtectionTarget : IEquatable<ProtectionTarget>
    {
        public string Kind { get; set; }
        public string OptionId { get; set; }
        public int? StartPercent { get; set; }
        public int? StopPercent { get; set; }

        public ProtectionTarget Clone()
        {
            return new ProtectionTarget
            {
                Kind = Kind,
                OptionId = OptionId,
                StartPercent = StartPercent,
                StopPercent = StopPercent
            };
        }

        public bool Equals(ProtectionTarget other)
        {
            if (ReferenceEquals(null, other)) return false;
            if (ReferenceEquals(this, other)) return true;

            return string.Equals(Kind, other.Kind, StringComparison.Ordinal)
                && string.Equals(OptionId, other.OptionId, StringComparison.OrdinalIgnoreCase)
                && StartPercent == other.StartPercent
                && StopPercent == other.StopPercent;
        }

        public override bool Equals(object obj)
        {
            return Equals(obj as ProtectionTarget);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = 17;
                hash = hash * 31 + (Kind != null ? StringComparer.Ordinal.GetHashCode(Kind) : 0);
                hash = hash * 31 + (OptionId != null ? StringComparer.OrdinalIgnoreCase.GetHashCode(OptionId) : 0);
                hash = hash * 31 + StartPercent.GetHashCode();
                hash = hash * 31 + StopPercent.GetHashCode();
                return hash;
            }
        }
    }

    public sealed class LimitOption
    {
        public string RegionId { get; set; } = string.Empty;
        public string Id { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Subtitle { get; set; } = string.Empty;
        public string IconKey { get; set; } = string.Empty;
        public ProtectionTarget Target { get; set; }
    }

    public sealed class ApplyResult
    {
        public ApplyStatus Status { get; set; } = ApplyStatus.Applied;
        public bool IsReadbackCacheOnly { get; set; }
    }
}
