using System.IO;
using Xunit;

namespace TopUpGuard.Tests
{
    public sealed class StartupRegistrationTests
    {
        [Fact]
        public void StartupRegistration_BuildRunCommand_QuotesAndNormalizesPath()
        {
            var relativeResult = TopUpGuard.Service.StartupRegistration.BuildRunCommand("relative/BatteryCare.exe");
            Assert.StartsWith("\"", relativeResult);
            Assert.EndsWith("\"", relativeResult);
            Assert.Contains(Path.GetFullPath("relative/BatteryCare.exe"), relativeResult);

            var absoluteResult = TopUpGuard.Service.StartupRegistration.BuildRunCommand(@"C:\My Apps\BatteryCare.exe");
            Assert.Equal("\"C:\\My Apps\\BatteryCare.exe\"", absoluteResult);
        }
    }
}
