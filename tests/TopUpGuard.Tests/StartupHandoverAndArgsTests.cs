using System;
using System.Collections.Generic;
using System.ComponentModel;
using TopUpGuard;
using Xunit;

namespace TopUpGuard.Tests
{
    public sealed class StartupHandoverAndArgsTests
    {
        [Fact]
        public void ParseArgs_MixedOrderAndSpacesInConfigPath_PreservesExactPath()
        {
            var opt = StartupHandover.ParseArgs(new[]
            {
                "--config", "C:\\Users\\A B\\state.json", "--show", "--handover-from", "4242"
            });
            Assert.Equal("C:\\Users\\A B\\state.json", opt.ConfigPath);
            Assert.True(opt.ShowOnStartup);
            Assert.Equal(4242, opt.HandoverFromPid);
            Assert.False(opt.Probe);
            Assert.False(opt.SelfTestSwitch);

            Assert.Throws<ArgumentException>(() => StartupHandover.ParseArgs(new[] { "--config" }));
            Assert.Throws<ArgumentException>(() => StartupHandover.ParseArgs(new[] { "--handover-from", "abc" }));
            Assert.Throws<ArgumentException>(() => StartupHandover.ParseArgs(new[] { "--handover-from", "-3" }));
            Assert.Throws<ArgumentException>(() => StartupHandover.ParseArgs(new[] { "--foo" }));

            Assert.Throws<ArgumentException>(() => StartupHandover.ParseArgs(new[] { "--handover-from" }));
            Assert.Throws<ArgumentException>(() => StartupHandover.ParseArgs(new[] { "--handover-from", "0" }));
            Assert.Throws<ArgumentException>(() => StartupHandover.ParseArgs(new[] { "--config", "   " }));
        }

        [Fact]
        public void ParseArgs_NullEmptyAndCaseInsensitiveFlags_ProduceExpectedDefaults()
        {
            foreach (var empty in new[] { null, new string[0] })
            {
                var def = StartupHandover.ParseArgs(empty);
                Assert.False(def.Probe);
                Assert.False(def.SelfTestSwitch);
                Assert.False(def.ShowOnStartup);
                Assert.Null(def.HandoverFromPid);
                Assert.Null(def.ConfigPath);
            }

            var flags = StartupHandover.ParseArgs(new[] { "--PROBE", "--Self-Test-Switch", "--SHOW", "--Config", "D:\\my dir\\a b.json" });
            Assert.True(flags.Probe);
            Assert.True(flags.SelfTestSwitch);
            Assert.True(flags.ShowOnStartup);
            Assert.Equal("D:\\my dir\\a b.json", flags.ConfigPath);
            Assert.Null(flags.HandoverFromPid);
        }

        [Fact]
        public void Handover_UacCancelOrException_DoesNotExitOldProcess()
        {
            var exitCalls = 0;
            var cancelled = StartupHandover.TryOldSideHandover(
                () => throw new Win32Exception(1223, "cancelled"),
                () => { exitCalls++; });
            Assert.False(cancelled);
            Assert.Equal(0, exitCalls);

            var generalFail = StartupHandover.TryOldSideHandover(
                () => throw new InvalidOperationException("failed to start"),
                () => { exitCalls++; });
            Assert.False(generalFail);
            Assert.Equal(0, exitCalls);
        }

        [Fact]
        public void Handover_SuccessfulUac_LaunchesThenExitsOldInStrictOrder()
        {
            var order = new List<string>();
            var result = StartupHandover.TryOldSideHandover(
                () => order.Add("startNew"),
                () => order.Add("exitOld"));

            Assert.True(result);
            Assert.Equal(new[] { "startNew", "exitOld" }, order);
        }

        [Fact]
        public void Handover_NewSideWaitsOldExitBeforeAcquiringMutex_TimeoutNeverAcquires()
        {
            var seq = new List<string>();
            var checkResults = new Queue<bool>(new[] { true, true, false });
            var acquireCount = 0;

            var scenarioA = StartupHandover.WaitAndAcquireMutex(
                1234,
                pid =>
                {
                    seq.Add("check");
                    return checkResults.Dequeue();
                },
                ms => seq.Add("sleep"),
                () =>
                {
                    acquireCount++;
                    seq.Add("acquire");
                    return true;
                });

            Assert.True(scenarioA);
            Assert.Equal(1, acquireCount);
            Assert.Equal(new[] { "check", "sleep", "check", "sleep", "check", "acquire" }, seq);

            var acquireCallsB = 0;
            var scenarioB = StartupHandover.WaitAndAcquireMutex(
                1234,
                pid => true,
                ms => { },
                () => { acquireCallsB++; return true; },
                maxWaitAttempts: 5,
                sleepStepMs: 1);
            Assert.False(scenarioB);
            Assert.Equal(0, acquireCallsB);

            var acquireCallsC = 0;
            var scenarioC = StartupHandover.WaitAndAcquireMutex(
                0,
                pid => throw new InvalidOperationException("must not check pid when oldPid <= 0"),
                ms => throw new InvalidOperationException("must not sleep when oldPid <= 0"),
                () => { acquireCallsC++; return true; });
            Assert.True(scenarioC);
            Assert.Equal(1, acquireCallsC);

            var scenarioCFalse = StartupHandover.WaitAndAcquireMutex(
                -5,
                pid => true,
                ms => { },
                () => false);
            Assert.False(scenarioCFalse);
        }

        [Fact]
        public void StartupHandoverAndLaunchOptions_HaveExpectedNamespaceAndProperties()
        {
            Assert.Equal("TopUpGuard", typeof(StartupHandover).Namespace);
            Assert.Equal("TopUpGuard", typeof(LaunchOptions).Namespace);
            var opt = new LaunchOptions();
            Assert.False(opt.Probe);
            Assert.False(opt.SelfTestSwitch);
            Assert.False(opt.ShowOnStartup);
            Assert.Null(opt.HandoverFromPid);
            Assert.Null(opt.ConfigPath);
        }
    }
}
