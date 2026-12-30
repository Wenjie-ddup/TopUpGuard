using System;
using System.IO;
using TopUpGuard.Service;
using Xunit;

namespace TopUpGuard.Tests
{
    public sealed class BatteryReportExporterTests
    {
        [Fact]
        public void BuildReportFilePath_IsUniqueForAdjacentTimestamps()
        {
            var t = new DateTime(2026, 12, 23, 1, 2, 3, 400);
            var p1 = BatteryReportExporter.BuildReportFilePath(t);
            var p2 = BatteryReportExporter.BuildReportFilePath(t.AddMilliseconds(1));
            var p3 = BatteryReportExporter.BuildReportFilePath(t.AddTicks(7));

            Assert.EndsWith(".html", p1);
            Assert.StartsWith("topupguard-battery-report-", Path.GetFileName(p1));
            Assert.Equal(Path.GetTempPath(), Path.GetDirectoryName(p1) + Path.DirectorySeparatorChar);
            Assert.NotEqual(p1, p2);
            Assert.NotEqual(p1, p3);
        }
    }
}
