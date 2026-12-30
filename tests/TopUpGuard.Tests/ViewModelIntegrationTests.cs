using System;
using System.Threading.Tasks;
using TopUpGuard.Battery;
using TopUpGuard.Diagnostics;
using TopUpGuard.Policy;
using TopUpGuard.Service;
using TopUpGuard.UI;
using System.IO;
using Xunit;

namespace TopUpGuard.Tests
{
    public sealed class ViewModelIntegrationTests
    {
        [Fact]
        public async Task CoordinatorLocalNotice_FlowsIntoViewModel_AndSurvivesSteadyTicks()
        {
            var dir = Path.Combine(Path.GetTempPath(), "BatteryCareTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var fake = new BatteryCoordinatorTests.FakeBatteryController { CurrentMode = ChargeMode.Conservation };
                var c = new BatteryCoordinator(fake, new StateStore(Path.Combine(dir, "state.json")), new AppLogger(Path.Combine(dir, "logs")));
                await c.InitializeAsync();

                c.ReportLocalNotice("开机自启设置失败：模拟错误");
                var vm1 = BuildFrom(c, false);

                await c.TickAsync();
                await c.TickAsync();
                var vm2 = BuildFrom(c, false);

                Assert.Equal("开机自启设置失败：模拟错误", vm1.StatusText);
                Assert.Equal(vm1.StatusText, vm2.StatusText);

                c.ReportLocalNotice("电池报告已导出");
                var vm3 = BuildFrom(c, true);
                Assert.Equal("电池报告已导出", vm3.StatusText);
                Assert.True(vm3.StartupChecked);
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        private static DashboardViewModel BuildFrom(BatteryCoordinator c, bool startupEnabled)
        {
            return DashboardViewModelBuilder.Build(new DashboardInputs
            {
                Snapshot = c.LastSnapshot,
                State = c.State,
                LastError = c.LastError,
                StatusNotice = c.StatusNotice,
                IsInCooldown = c.IsInCooldown,
                IsManualBusy = c.IsManualBusy,
                StartupEnabled = startupEnabled,
                ExportBusy = false,
                NowUtc = DateTimeOffset.UtcNow
            });
        }
    }
}
