using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PicoManager.Server.Models;

namespace PicoManager.Server.Services
{
    public class VoiceServiceHost : IHostedService, IDisposable
    {
        private readonly ILogger<VoiceServiceHost> _logger;
        private readonly ConfigService _configService;
        private readonly IWebHostEnvironment _env;
        private Process? _serverProcess;
        private CancellationTokenSource? _monitorCts;
        private bool _isDisposed;
        private string _serverExePath = string.Empty;
        private string _configPath = string.Empty;

        public bool IsRunning => _serverProcess != null && !_serverProcess.HasExited;

        public VoiceServiceHost(
            ILogger<VoiceServiceHost> logger,
            ConfigService configService,
            IWebHostEnvironment env)
        {
            _logger = logger;
            _configService = configService;
            _env = env;
            ResolvePaths();
        }

        private void ResolvePaths()
        {
            string[] possibleDirs = new[]
            {
                Path.Combine(_env.ContentRootPath, "VoiceServer"),
                Path.Combine(AppContext.BaseDirectory, "VoiceServer"),
                Path.Combine(_env.ContentRootPath, "..", "VoiceServer"),
                Path.Combine(_env.ContentRootPath, "..", "..", "VoiceServer")
            };

            foreach (var dir in possibleDirs)
            {
                string exe = Path.Combine(dir, "livekit-server.exe");
                if (File.Exists(exe))
                {
                    _serverExePath = Path.GetFullPath(exe);
                    _configPath = Path.GetFullPath(Path.Combine(dir, "livekit.yaml"));
                    _logger.LogInformation("[VoiceService] 成功定位 LiveKit 语音核心: {ExePath}", _serverExePath);
                    return;
                }
            }

            // 默认回退
            _serverExePath = Path.Combine(_env.ContentRootPath, "VoiceServer", "livekit-server.exe");
            _configPath = Path.Combine(_env.ContentRootPath, "VoiceServer", "livekit.yaml");
        }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            var config = _configService.CurrentConfig.VoiceConfig;
            if (!config.Enabled)
            {
                _logger.LogInformation("[VoiceService] 语音服务在配置中被禁用 (VoiceConfig.Enabled = false)");
                return Task.CompletedTask;
            }

            StartServerProcess();

            _monitorCts = new CancellationTokenSource();
            _ = Task.Run(() => MonitorLoopAsync(_monitorCts.Token), _monitorCts.Token);

            return Task.CompletedTask;
        }

        public void StartServerProcess()
        {
            try
            {
                // 先清理残留的孤儿 livekit-server 进程
                KillExistingProcesses();

                if (!File.Exists(_serverExePath))
                {
                    _logger.LogWarning("[VoiceService] 未找到 livekit-server.exe (路径: {Path})，语音服务未启动。若需要语音对讲与广播，请将二进制文件放置于该目录。", _serverExePath);
                    return;
                }

                string args = File.Exists(_configPath)
                    ? $"--config \"{_configPath}\""
                    : "--dev";

                var psi = new ProcessStartInfo
                {
                    FileName = _serverExePath,
                    Arguments = args,
                    WorkingDirectory = Path.GetDirectoryName(_serverExePath),
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };

                _serverProcess = new Process { StartInfo = psi, EnableRaisingEvents = true };

                _serverProcess.OutputDataReceived += (s, e) =>
                {
                    if (!string.IsNullOrWhiteSpace(e.Data))
                    {
                        _logger.LogDebug("[LiveKitCore] {Message}", e.Data);
                    }
                };

                _serverProcess.ErrorDataReceived += (s, e) =>
                {
                    if (!string.IsNullOrWhiteSpace(e.Data))
                    {
                        _logger.LogWarning("[LiveKitCore ERR] {Message}", e.Data);
                    }
                };

                _serverProcess.Exited += (s, e) =>
                {
                    _logger.LogWarning("[VoiceService] LiveKit 核心进程已退出，退出码: {ExitCode}", _serverProcess?.ExitCode ?? -1);
                };

                _serverProcess.Start();
                _serverProcess.BeginOutputReadLine();
                _serverProcess.BeginErrorReadLine();

                _logger.LogInformation("★ [VoiceService] 局域网语音核心服务启动成功！(Port: {Port}, 房间隔离与对讲已激活)", _configService.CurrentConfig.VoiceConfig.Port);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[VoiceService] 启动 LiveKit 语音核心失败: {Message}", ex.Message);
            }
        }

        private async Task MonitorLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(5000, ct);

                    var config = _configService.CurrentConfig.VoiceConfig;
                    if (!config.Enabled) continue;

                    // 若进程意外退出且未被手动停止，执行守护自动重启
                    if (_serverProcess == null || _serverProcess.HasExited)
                    {
                        _logger.LogWarning("[VoiceService] 检测到语音核心进程未运行，正在尝试自动守护重启...");
                        StartServerProcess();
                    }
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "[VoiceService] 守护循环发生异常: {Message}", ex.Message);
                }
            }
        }

        public async Task<bool> CheckHealthAsync()
        {
            if (!IsRunning) return false;
            try
            {
                using var client = new TcpClient();
                var connectTask = client.ConnectAsync("127.0.0.1", _configService.CurrentConfig.VoiceConfig.Port);
                var completed = await Task.WhenAny(connectTask, Task.Delay(600));
                return completed == connectTask && client.Connected;
            }
            catch
            {
                return false;
            }
        }

        public void Stop()
        {
            try
            {
                _monitorCts?.Cancel();
                _monitorCts?.Dispose();
                _monitorCts = null;

                if (_serverProcess != null && !_serverProcess.HasExited)
                {
                    _serverProcess.Kill(entireProcessTree: true);
                    _serverProcess.WaitForExit(1500);
                    _serverProcess.Dispose();
                    _serverProcess = null;
                    _logger.LogInformation("[VoiceService] LiveKit 语音核心进程已安全终止，端口释放。");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[VoiceService] 终止语音服务异常: {Message}", ex.Message);
            }
        }

        private void KillExistingProcesses()
        {
            try
            {
                foreach (var p in Process.GetProcessesByName("livekit-server"))
                {
                    p.Kill(entireProcessTree: true);
                }
            }
            catch { }
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            Stop();
            return Task.CompletedTask;
        }

        public void Dispose()
        {
            if (!_isDisposed)
            {
                Stop();
                _isDisposed = true;
            }
        }
    }
}
