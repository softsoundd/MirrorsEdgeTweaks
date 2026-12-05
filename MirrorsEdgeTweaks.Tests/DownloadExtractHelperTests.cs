using MirrorsEdgeTweaks.Services;
using MirrorsEdgeTweaks.Tests.Fakes;
using MirrorsEdgeTweaks.Tests.TestSupport;
using MirrorsEdgeTweaks.ViewModels;
using System.IO.Compression;

namespace MirrorsEdgeTweaks.Tests
{
    public class DownloadExtractHelperTests
    {
        private sealed class TestBusyViewModel : BusyViewModel
        {
            public TestBusyViewModel(GameSession session, GameStatusViewModel gameStatus, DownloadProgressViewModel downloadProgress)
                : base(session, gameStatus, downloadProgress)
            {
            }

            public Task<string?> RunExtractAsync(
                IDownloadService download,
                IFileService fileService,
                string url,
                string extractPath,
                string statusPrefix,
                Func<string, string, Task>? customExtract = null,
                Func<Task>? afterExtract = null) =>
                RunDownloadAndExtractAsync(download, fileService, url, extractPath, statusPrefix, customExtract, afterExtract);
        }

        [Fact]
        public async Task RunDownloadAndExtractAsync_DownloadsExtractsAndDeletesTempZip()
        {
            using var temp = new TempDirectory();
            string extractPath = Path.Combine(temp.Path, "extract");
            Directory.CreateDirectory(extractPath);

            var fileService = new TempDirectoryFileService(Path.Combine(temp.Path, "tmp"));
            var download = new FakeDownloadService();
            var session = new GameSession();
            var gameStatus = new GameStatusViewModel();
            var downloadProgress = new DownloadProgressViewModel();
            var vm = new TestBusyViewModel(session, gameStatus, downloadProgress);

            await vm.RunExtractAsync(download, fileService, "https://example.test/asset.zip", extractPath, "test files");

            Assert.True(File.Exists(Path.Combine(extractPath, "payload.txt")));
            Assert.Empty(Directory.GetFiles(fileService.GetTempPath(), "metweaks_*.zip"));
        }

        [Fact]
        public async Task RunDownloadAndExtractAsync_InvokesAfterExtractHook()
        {
            using var temp = new TempDirectory();
            string extractPath = Path.Combine(temp.Path, "extract");
            Directory.CreateDirectory(extractPath);

            var fileService = new TempDirectoryFileService(Path.Combine(temp.Path, "tmp"));
            var download = new FakeDownloadService();
            var session = new GameSession();
            var gameStatus = new GameStatusViewModel();
            var downloadProgress = new DownloadProgressViewModel();
            var vm = new TestBusyViewModel(session, gameStatus, downloadProgress);
            bool afterExtractCalled = false;

            await vm.RunExtractAsync(
                download,
                fileService,
                "https://example.test/asset.zip",
                extractPath,
                "test files",
                afterExtract: () =>
                {
                    afterExtractCalled = true;
                    return Task.CompletedTask;
                });

            Assert.True(afterExtractCalled);
        }

        [Fact]
        public async Task RunDownloadAndExtractAsync_ReturnsTheDownloadsValidator()
        {
            using var temp = new TempDirectory();
            string extractPath = Path.Combine(temp.Path, "extract");
            Directory.CreateDirectory(extractPath);

            var fileService = new TempDirectoryFileService(Path.Combine(temp.Path, "tmp"));
            var vm = new TestBusyViewModel(new GameSession(), new GameStatusViewModel(), new DownloadProgressViewModel());

            string? validator = await vm.RunExtractAsync(new FakeDownloadService(), fileService, "https://example.test/asset.zip", extractPath, "test files");

            Assert.Equal(FakeDownloadService.Validator, validator);
        }

        [Fact]
        public async Task RunDownloadAndExtractAsync_ReportsMonotonicProgressAndFlushesTo100()
        {
            using var temp = new TempDirectory();
            string extractPath = Path.Combine(temp.Path, "extract");
            Directory.CreateDirectory(extractPath);

            var fileService = new TempDirectoryFileService(Path.Combine(temp.Path, "tmp"));
            var download = new RapidProgressFakeDownloadService();
            var downloadProgress = new DownloadProgressViewModel();
            var vm = new TestBusyViewModel(new GameSession(), new GameStatusViewModel(), downloadProgress);

            var progressValues = new List<double>();
            double maxProgress = 0;
            downloadProgress.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(DownloadProgressViewModel.DownloadProgressValue))
                    return;

                progressValues.Add(downloadProgress.DownloadProgressValue);
                maxProgress = Math.Max(maxProgress, downloadProgress.DownloadProgressValue);
            };

            await vm.RunExtractAsync(download, fileService, "https://example.test/asset.zip", extractPath, "test files");

            Assert.Equal(100, maxProgress);
            Assert.NotEmpty(progressValues);
            for (int i = 1; i < progressValues.Count; i++)
            {
                if (progressValues[i] < progressValues[i - 1])
                {
                    Assert.Equal(0, progressValues[i]);
                    break;
                }
            }
        }

        [Fact]
        public async Task RunDownloadAndExtractAsync_DoesNotRewriteStatusWithPercentDuringDownload()
        {
            using var temp = new TempDirectory();
            string extractPath = Path.Combine(temp.Path, "extract");
            Directory.CreateDirectory(extractPath);

            var fileService = new TempDirectoryFileService(Path.Combine(temp.Path, "tmp"));
            var download = new RapidProgressFakeDownloadService();
            var gameStatus = new GameStatusViewModel();
            var downloadProgress = new DownloadProgressViewModel();
            var vm = new TestBusyViewModel(new GameSession(), gameStatus, downloadProgress);

            var statusSnapshots = new List<string>();
            gameStatus.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(GameStatusViewModel.Status))
                    statusSnapshots.Add(gameStatus.Status);
            };

            await vm.RunExtractAsync(download, fileService, "https://example.test/asset.zip", extractPath, "test files");

            Assert.Contains(statusSnapshots, s => s == "Downloading test files...");
            Assert.DoesNotContain(statusSnapshots, s => s.Contains('%'));
            Assert.DoesNotContain(statusSnapshots, s => s.Contains('('));
        }

        [Fact]
        public async Task RunDownloadAndExtractAsync_AddsContentLengthToDownloadingStatus()
        {
            IReadOnlyList<string> statusSnapshots = await CaptureDownloadStatus(new SizedDownloadService(1536));

            Assert.Equal(
            [
                "Downloading test files...",
                "Downloading test files (1.5 KB)...",
                "Extracting test files...",
                "Ready."
            ], statusSnapshots);
        }

        [Theory]
        [InlineData(512, "512 B")]
        [InlineData(1023, "1023 B")]
        [InlineData(1024, "1.0 KB")]
        [InlineData(1_048_524, "1023.9 KB")]
        [InlineData(1_048_525, "1.0 MB")]
        [InlineData(1_048_576, "1.0 MB")]
        [InlineData(19_398_656, "18.5 MB")]
        [InlineData(1_073_689_395, "1023.9 MB")]
        [InlineData(1_073_689_396, "1.0 GB")]
        [InlineData(1_073_741_824, "1.0 GB")]
        public async Task RunDownloadAndExtractAsync_FormatsContentLength(long bytes, string size)
        {
            IReadOnlyList<string> statusSnapshots = await CaptureDownloadStatus(new SizedDownloadService(bytes));

            Assert.Contains($"Downloading test files ({size})...", statusSnapshots);
        }

        [Fact]
        public void DownloadProgressViewModel_IsDownloadProgressPercentVisible_OnlyWhenDeterminateAndVisible()
        {
            var progress = new DownloadProgressViewModel();

            Assert.False(progress.IsDownloadProgressPercentVisible);

            progress.IsDownloadProgressVisible = true;
            Assert.True(progress.IsDownloadProgressPercentVisible);

            progress.IsDownloadProgressIndeterminate = true;
            Assert.False(progress.IsDownloadProgressPercentVisible);

            progress.IsDownloadProgressIndeterminate = false;
            Assert.True(progress.IsDownloadProgressPercentVisible);
        }

        private sealed class FakeDownloadService : IDownloadService
        {
            public const string Validator = "\"0x8DF41C31BD7C9B8\"";

            public Task<string?> DownloadToFileAsync(string url, string destinationPath, Action<double>? onProgress = null, Action<long>? onContentLength = null, CancellationToken cancellationToken = default)
            {
                onProgress?.Invoke(50);
                WritePayloadZip(destinationPath);
                onProgress?.Invoke(100);
                return Task.FromResult<string?>(Validator);
            }

            public Task<string?> GetValidatorAsync(string url, CancellationToken cancellationToken = default) =>
                Task.FromResult<string?>(Validator);
        }

        private sealed class RapidProgressFakeDownloadService : IDownloadService
        {
            public Task<string?> DownloadToFileAsync(string url, string destinationPath, Action<double>? onProgress = null, Action<long>? onContentLength = null, CancellationToken cancellationToken = default)
            {
                for (int i = 0; i <= 100; i += 5)
                    onProgress?.Invoke(i);

                WritePayloadZip(destinationPath);
                return Task.FromResult<string?>(null);
            }

            public Task<string?> GetValidatorAsync(string url, CancellationToken cancellationToken = default) =>
                Task.FromResult<string?>(null);
        }

        private async Task<IReadOnlyList<string>> CaptureDownloadStatus(IDownloadService download)
        {
            using var temp = new TempDirectory();
            string extractPath = Path.Combine(temp.Path, "extract");
            Directory.CreateDirectory(extractPath);

            var fileService = new TempDirectoryFileService(Path.Combine(temp.Path, "tmp"));
            var gameStatus = new GameStatusViewModel();
            var vm = new TestBusyViewModel(new GameSession(), gameStatus, new DownloadProgressViewModel());
            var statusSnapshots = new List<string>();
            gameStatus.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(GameStatusViewModel.Status))
                    statusSnapshots.Add(gameStatus.Status);
            };

            await vm.RunExtractAsync(download, fileService, "https://example.test/asset.zip", extractPath, "test files");
            return statusSnapshots;
        }

        private sealed class SizedDownloadService : IDownloadService
        {
            private readonly long _bytes;

            public SizedDownloadService(long bytes) => _bytes = bytes;

            public Task<string?> DownloadToFileAsync(string url, string destinationPath, Action<double>? onProgress = null, Action<long>? onContentLength = null, CancellationToken cancellationToken = default)
            {
                onContentLength?.Invoke(_bytes);
                onProgress?.Invoke(100);
                WritePayloadZip(destinationPath);
                return Task.FromResult<string?>(null);
            }

            public Task<string?> GetValidatorAsync(string url, CancellationToken cancellationToken = default) =>
                Task.FromResult<string?>(null);
        }

        private static void WritePayloadZip(string destinationPath)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);

            using var zipStream = File.Create(destinationPath);
            using var archive = new ZipArchive(zipStream, ZipArchiveMode.Create, leaveOpen: true);
            var entry = archive.CreateEntry("payload.txt");
            using var entryStream = entry.Open();
            using var writer = new StreamWriter(entryStream);
            writer.Write("ok");
        }
    }
}
