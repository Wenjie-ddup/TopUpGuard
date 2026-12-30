using System.IO;
using TopUpGuard.Service;
using Xunit;

namespace TopUpGuard.Tests
{
    public sealed class StartupRegistrationTests
    {
        [Fact]
        public void StartupRegistration_BuildRunCommand_QuotesAndNormalizesPath()
        {
            var relativeResult = StartupRegistration.BuildRunCommand("relative/TopUpGuard.exe");
            Assert.StartsWith("\"", relativeResult);
            Assert.EndsWith("\"", relativeResult);
            Assert.Contains(Path.GetFullPath("relative/TopUpGuard.exe"), relativeResult);

            var absoluteResult = StartupRegistration.BuildRunCommand(@"C:\My Apps\TopUpGuard.exe");
            Assert.Equal("\"C:\\My Apps\\TopUpGuard.exe\"", absoluteResult);
        }

        [Fact]
        public void StartupRegistration_ValueName_IsTopUpGuardConstant()
        {
            Assert.Equal("TopUpGuard", StartupRegistration.ValueName);
            Assert.DoesNotContain("BatteryCare", StartupRegistration.ValueName);
        }
    }
}
