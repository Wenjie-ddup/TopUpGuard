using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Xunit;

namespace TopUpGuard.Tests
{
    public sealed class RepositoryAssetsTests
    {
        private static readonly string[] RequiredPublicFiles =
        {
            "README.md",
            "README.zh-CN.md",
            "LICENSE",
            "CONTRIBUTING.md",
            "SECURITY.md",
            "docs/compatibility.md",
            ".github/workflows/ci.yml",
            ".github/ISSUE_TEMPLATE/config.yml",
            ".github/ISSUE_TEMPLATE/bug_report.yml",
            ".github/ISSUE_TEMPLATE/compatibility_report.yml",
            "tools/build-release.ps1"
        };

        [Fact]
        public void PublicFiles_Exist_AndGitIgnoreCoversBuildAndInternalArtifacts()
        {
            var root = FindRepoRoot();
            foreach (var relative in RequiredPublicFiles)
            {
                var full = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
                Assert.True(File.Exists(full), "Missing required public file: " + relative);
                Assert.True(new FileInfo(full).Length > 0, "Public file is empty: " + relative);
            }

            var gitignore = File.ReadAllText(Path.Combine(root, ".gitignore"));
            foreach (var keyword in new[] { "bin", "obj", "artifacts", ".superpowers", "docs/superpowers", "TestResults", "dist-release" })
            {
                Assert.Contains(keyword, gitignore);
            }
        }

        [Fact]
        public void License_IsMitWithExpectedHolder_AndReadmesLinkEachOther()
        {
            var root = FindRepoRoot();
            var license = ReadRequired(root, "LICENSE");
            Assert.Contains("MIT License", license);
            Assert.Contains("Copyright (c) 2026 Wenjie-ddup", license);
            Assert.Contains("Permission is hereby granted, free of charge, to any person obtaining a copy", license);
            Assert.Contains("THE SOFTWARE IS PROVIDED \"AS IS\"", license);

            var zh = ReadRequired(root, "README.zh-CN.md");
            var en = ReadRequired(root, "README.md");

            Assert.Contains("TopUpGuard", en);
            Assert.Contains("README.zh-CN.md", en);
            Assert.Contains("[English](README.md)", en);
            Assert.Contains("[简体中文](README.zh-CN.md)", en);
            Assert.Contains("README.md", zh);
            Assert.Contains("[English](README.md)", zh);
            Assert.Contains("[简体中文](README.zh-CN.md)", zh);

            foreach (var badge in new[]
            {
                "https://github.com/Wenjie-ddup/TopUpGuard/actions/workflows/ci.yml/badge.svg",
                "https://img.shields.io/github/v/release/Wenjie-ddup/TopUpGuard",
                "https://img.shields.io/badge/license-MIT-green.svg"
            })
            {
                Assert.Contains(badge, en);
                Assert.Contains(badge, zh);
            }

            foreach (var token in new[] { "MIT", "Verified", "Experimental", "SHA256", "LenovoDisabled", "ThinkPad", "ARM64", "docs/images/", "TopUpGuard-v1.0.0-win-x64.zip", "SHA256SUMS.txt" })
            {
                Assert.Contains(token, en);
                Assert.Contains(token, zh);
            }

            Assert.Contains("--probe", en);
            Assert.Contains("--show", en);
            Assert.Contains("--self-test-switch", en);
            Assert.Contains("--handover-from", en);
            Assert.Contains("--config", en);

            Assert.Contains("联想电脑管家", zh);
            Assert.Contains("PT0S", zh);
            Assert.Contains("以管理员身份重启", zh);
            Assert.Contains("允许外部修改覆盖默认保护", zh);
            Assert.Contains("导出适配诊断 (JSON)", zh);

            foreach (var text in new[] { en, zh })
            {
                Assert.DoesNotContain("TBD", text);
                Assert.DoesNotContain("TODO:", text);
                AssertNoPersonalPaths(text);
            }
        }

        [Fact]
        public void GitHubWorkflow_UsesGitHubHostedReleaseWithoutThirdPartyReleaseAction()
        {
            var root = FindRepoRoot();
            var ciPath = Path.Combine(root, ".github", "workflows", "ci.yml");
            Assert.True(File.Exists(ciPath), "ci.yml missing");
            var ci = ReadRequired(root, ".github/workflows/ci.yml");

            foreach (var token in new[]
            {
                "name: CI",
                "runs-on: windows-latest",
                "dotnet restore TopUpGuard.sln",
                "dotnet test",
                "RunConfiguration.TargetPlatform=x64",
                "contents: read",
                "contents: write",
                "startsWith(github.ref, 'refs/tags/v')",
                "tools/build-release.ps1",
                "gh release create",
                "--verify-tag",
                "GITHUB_TOKEN",
                "dist-release/TopUpGuard-${{ github.ref_name }}-win-x64.zip",
                "dist-release/SHA256SUMS.txt"
            })
            {
                Assert.Contains(token, ci);
            }

            Assert.DoesNotContain("softprops", ci);
            Assert.DoesNotContain("action-gh-release", ci);
            Assert.DoesNotContain("ncipollo/", ci);
            Assert.DoesNotContain("marvinpinto", ci);
            Assert.DoesNotContain('\t', ci);

            var usesMatches = Regex.Matches(ci, @"(?m)^\s*uses:\s*([^\s#]+)");
            Assert.NotEmpty(usesMatches);
            foreach (Match m in usesMatches)
            {
                var action = m.Groups[1].Value;
                Assert.True(
                    action.StartsWith("actions/checkout@", StringComparison.Ordinal) ||
                    action.StartsWith("actions/setup-dotnet@", StringComparison.Ordinal),
                    "Unexpected third-party action reference: " + action);
            }

            foreach (var rel in new[]
            {
                ".github/workflows/ci.yml",
                ".github/ISSUE_TEMPLATE/config.yml",
                ".github/ISSUE_TEMPLATE/bug_report.yml",
                ".github/ISSUE_TEMPLATE/compatibility_report.yml"
            })
            {
                var text = ReadRequired(root, rel);
                Assert.DoesNotContain('\t', text);
            }

            var compat = ReadRequired(root, ".github/ISSUE_TEMPLATE/compatibility_report.yml");
            foreach (var token in new[]
            {
                "name:", "description:", "body:",
                "id: vendor", "lenovo", "dell", "hp", "asus", "other",
                "id: model", "id: bios_version",
                "id: result", "works-as-expected", "partly", "not-working", "read-only",
                "id: steps", "id: diagnostics", "render: json",
                "required: true"
            })
            {
                Assert.Contains(token, compat);
            }

            var issuePaths = new[] { "bug_report.yml", "compatibility_report.yml" };
            foreach (var name in issuePaths)
            {
                var text = ReadRequired(root, ".github/ISSUE_TEMPLATE/" + name);
                AssertNoPersonalPaths(text);
            }
        }

        [Fact]
        public void CompatibilityDoc_ListsReferenceModelAndExperimentalStatus()
        {
            var root = FindRepoRoot();
            var doc = ReadRequired(root, "docs/compatibility.md");
            foreach (var token in new[] { "21LF", "1.0.13.79", "Verified", "ThinkBook 14 G6+ AHP", "Experimental", "IdeaNotebookAddin" })
            {
                Assert.Contains(token, doc);
            }
            AssertNoPersonalPaths(doc);
        }

        [Fact]
        public void RepositoryAssets_PublicToolsFolderContainsOnlyCleanScripts()
        {
            var root = FindRepoRoot();
            var toolsDir = Path.Combine(root, "tools");
            Assert.True(Directory.Exists(toolsDir), "tools/ directory missing");

            var files = Directory.GetFiles(toolsDir).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            var expected = new[] { "build-release.ps1", "generate-icon.ps1" };
            Assert.Equal(expected, files);

            foreach (var file in files)
            {
                var full = Path.Combine(toolsDir, file);
                var bytes = File.ReadAllBytes(full);
                Assert.True(bytes.All(b => b < 128), file + " must be pure ASCII");
                var text = Encoding.ASCII.GetString(bytes);
                Assert.DoesNotContain("BatteryCare", text);
            }
        }

        [Fact]
        public void Readmes_AllReferencedImagesExist()
        {
            var root = FindRepoRoot();
            var imagesDir = Path.Combine(root, "docs", "images");
            Assert.True(Directory.Exists(imagesDir), "docs/images directory missing");

            var sets = new List<HashSet<string>>();
            foreach (var name in new[] { "README.md", "README.zh-CN.md" })
            {
                var text = ReadRequired(root, name);
                var paths = Regex.Matches(text, @"docs/images/[A-Za-z0-9._-]+\.png")
                    .Cast<Match>()
                    .Select(m => m.Value)
                    .ToList();
                var distinct = new HashSet<string>(paths, StringComparer.Ordinal);
                Assert.True(distinct.Count >= 2, name + " must reference at least 2 docs/images PNGs");
                foreach (var rel in distinct)
                {
                    var full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                    Assert.True(File.Exists(full), "Referenced image missing: " + rel);
                }
                sets.Add(distinct);
            }

            Assert.True(sets[0].SetEquals(sets[1]), "README.md and README.zh-CN.md should reference the same docs/images set");
        }

        [Fact]
        public async Task BuildReleaseScript_ProducesZipAndMatchingSha256_WhenBuildPresent()
        {
            var root = FindRepoRoot();
            var scriptPath = Path.Combine(root, "tools", "build-release.ps1");
            Assert.True(File.Exists(scriptPath), "tools/build-release.ps1 missing");

            var exePath = Path.Combine(root, "src", "TopUpGuard", "bin", "Release", "net48", "TopUpGuard.exe");
            Assert.True(File.Exists(exePath), "Release TopUpGuard.exe must be built before running tests: " + exePath);

            var distDir = Path.Combine(root, "dist-release");
            var zipPath = Path.Combine(distDir, "TopUpGuard-v0.0-test-win-x64.zip");
            var hashPath = Path.Combine(distDir, "SHA256SUMS.txt");
            var stageDir = Path.Combine(distDir, "TopUpGuard-win-x64");

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + scriptPath + "\" -Version \"v0.0-test\"",
                    WorkingDirectory = root,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                psi.EnvironmentVariables.Remove("PSModulePath");

                int exitCode;
                string stdOut;
                string stdErr;
                using (var p = Process.Start(psi))
                {
                    Assert.NotNull(p);
                    var outTask = p.StandardOutput.ReadToEndAsync();
                    var errTask = p.StandardError.ReadToEndAsync();
                    var exited = await Task.Run(() => p.WaitForExit(60000));
                    if (!exited)
                    {
                        try { p.Kill(); } catch { }
                        try { await Task.WhenAll(outTask, errTask); } catch { }
                        throw new Xunit.Sdk.XunitException("build-release.ps1 timed out after 60s and was killed.\nSTDOUT:\n" + SafeResult(outTask) + "\nSTDERR:\n" + SafeResult(errTask));
                    }

                    await Task.WhenAll(outTask, errTask);
                    exitCode = p.ExitCode;
                    stdOut = await outTask;
                    stdErr = await errTask;
                }

                if (exitCode != 0)
                {
                    throw new Xunit.Sdk.XunitException("build-release.ps1 failed with exit code " + exitCode + ".\nSTDOUT:\n" + stdOut + "\nSTDERR:\n" + stdErr);
                }

                Assert.Contains("BUILD_PACKAGE_SUCCESS=True", stdOut);
                Assert.True(File.Exists(zipPath), "Zip not created: " + zipPath);
                Assert.True(File.Exists(hashPath), "SHA256SUMS.txt not created");

                using (var zip = ZipFile.OpenRead(zipPath))
                {
                    var entries = zip.Entries.Select(e => e.FullName).ToList();
                    Assert.Contains("TopUpGuard.exe", entries);
                    Assert.Contains("TopUpGuard.exe.config", entries);
                    Assert.Contains("README.txt", entries);
                    Assert.Contains("README.zh-CN.md", entries);
                    Assert.DoesNotContain(entries, e => e.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase));
                    Assert.DoesNotContain(entries, e => e.EndsWith(".dll", StringComparison.OrdinalIgnoreCase));

                    var readmeEntry = zip.Entries.First(e => string.Equals(e.FullName, "README.txt", StringComparison.Ordinal));
                    using (var stream = readmeEntry.Open())
                    using (var ms = new MemoryStream())
                    {
                        stream.CopyTo(ms);
                        var bytes = ms.ToArray();
                        Assert.True(bytes.Length > 0 && bytes.All(b => b < 128), "README.txt must be pure ASCII");
                    }
                }

                string expectedHex;
                using (var sha = SHA256.Create())
                {
                    var hash = sha.ComputeHash(File.ReadAllBytes(zipPath));
                    expectedHex = BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
                }

                var sumsText = File.ReadAllText(hashPath).Trim();
                Assert.Equal(expectedHex + "  TopUpGuard-v0.0-test-win-x64.zip", sumsText);
                Assert.Contains("BUILD_SHA256=" + expectedHex, stdOut);
            }
            finally
            {
                if (File.Exists(zipPath)) File.Delete(zipPath);
                if (File.Exists(hashPath)) File.Delete(hashPath);
                if (Directory.Exists(stageDir)) Directory.Delete(stageDir, true);
            }
        }

        private static string SafeResult(Task<string> task)
        {
            try { return task.Status == TaskStatus.RanToCompletion ? task.GetAwaiter().GetResult() : "<incomplete>"; }
            catch (Exception ex) { return "<error: " + ex.Message + ">"; }
        }

        private static void AssertNoPersonalPaths(string text)
        {
            Assert.DoesNotContain("60" + "567", text);
            Assert.DoesNotContain("MP2M" + "HJP6", text);
            Assert.DoesNotContain("D:" + "\\Kimi", text);
            Assert.DoesNotContain("D:" + "/Kimi", text);
            Assert.DoesNotContain("Kimi" + " Project", text);
            Assert.DoesNotContain("C:\\Users\\", text);
        }

        private static string ReadRequired(string root, string relative)
        {
            var full = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing required public file: " + relative);
            return File.ReadAllText(full);
        }

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "TopUpGuard.sln")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate TopUpGuard.sln in ancestors of " + AppContext.BaseDirectory);
        }
    }
}
