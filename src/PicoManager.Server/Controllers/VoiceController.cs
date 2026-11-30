using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using PicoManager.Server.Hubs;
using PicoManager.Server.Models;
using PicoManager.Server.Native;
using PicoManager.Server.Services;

namespace PicoManager.Server.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class VoiceController : ControllerBase
    {
        private readonly VoiceServiceHost _voiceHost;
        private readonly ConfigService _configService;
        private readonly PicoDeviceManager _deviceManager;
        private readonly IHubContext<PicoHub> _hubContext;

        public VoiceController(
            VoiceServiceHost voiceHost,
            ConfigService configService,
            PicoDeviceManager deviceManager,
            IHubContext<PicoHub> hubContext)
        {
            _voiceHost = voiceHost;
            _configService = configService;
            _deviceManager = deviceManager;
            _hubContext = hubContext;
        }

        /// <summary>
        /// 获取局域网语音服务运行状态与房间分配拓扑
        /// </summary>
        [HttpGet("status")]
        public async Task<IActionResult> GetStatus()
        {
            var config = _configService.CurrentConfig.VoiceConfig;
            bool healthy = await _voiceHost.CheckHealthAsync();

            var currentGroups = _configService.CurrentConfig.Groups ?? new List<DeviceGroup>();
            var rooms = new List<VoiceRoomInfo>();

            // 1. 默认通用房间
            var onlineDeviceCount = _deviceManager.GetAllDevices().Count(d => d.Online);
            rooms.Add(new VoiceRoomInfo
            {
                RoomName = config.DefaultRoom,
                GroupId = "default",
                GroupName = "默认全场公用频道",
                ParticipantCount = onlineDeviceCount
            });

            // 2. 各游戏分组专属房间
            foreach (var g in currentGroups)
            {
                rooms.Add(new VoiceRoomInfo
                {
                    RoomName = $"room_{g.Id}",
                    GroupId = g.Id,
                    GroupName = g.Name,
                    ParticipantCount = g.DeviceIdentifiers?.Count ?? 0,
                    Participants = g.DeviceIdentifiers ?? new List<string>()
                });
            }

            return Ok(new VoiceStatusResponse
            {
                Enabled = config.Enabled,
                IsRunning = healthy,
                Port = config.Port,
                ServerUrl = $"ws://{Request.Host.Host}:{config.Port}",
                Rooms = rooms,
                ActiveParticipantCount = _deviceManager.GetAllDevices().Count(d => d.Online)
            });
        }

        /// <summary>
        /// 为头显或管理员中控台签发局域网加入 Token，自动实现多游戏房间隔离
        /// </summary>
        [HttpGet("token")]
        public IActionResult GetVoiceToken(
            [FromQuery] string? deviceSn = null, 
            [FromQuery] string? groupId = null, 
            [FromQuery] string role = "player",
            [FromQuery] string? customRoom = null)
        {
            var config = _configService.CurrentConfig.VoiceConfig;
            if (!config.Enabled)
            {
                return BadRequest(new { success = false, message = "语音服务已在配置中禁用" });
            }

            bool isAdmin = string.Equals(role, "admin", StringComparison.OrdinalIgnoreCase) 
                        || string.Equals(role, "coach", StringComparison.OrdinalIgnoreCase);

            string assignedRoom = config.DefaultRoom;
            string targetGroupId = groupId ?? string.Empty;
            string targetGroupName = "全场频道";

            // 1. 确定房间分配 (多游戏房间隔离核心算法)
            if (!string.IsNullOrWhiteSpace(customRoom))
            {
                assignedRoom = customRoom;
            }
            else if (isAdmin)
            {
                // 管理员：若指定了组，进入该组；若未指定，进入默认广播房
                if (!string.IsNullOrWhiteSpace(groupId))
                {
                    var group = _configService.CurrentConfig.Groups.FirstOrDefault(g => g.Id == groupId);
                    if (group != null)
                    {
                        assignedRoom = $"room_{group.Id}";
                        targetGroupId = group.Id;
                        targetGroupName = group.Name;
                    }
                }
            }
            else
            {
                // 头显玩家：优先使用传入的 groupId；若无，按 SN 自动查询所属设备分组
                var currentGroups = _configService.CurrentConfig.Groups ?? new List<DeviceGroup>();
                DeviceGroup? matchedGroup = null;

                if (!string.IsNullOrWhiteSpace(groupId))
                {
                    matchedGroup = currentGroups.FirstOrDefault(g => g.Id == groupId);
                }
                else if (!string.IsNullOrWhiteSpace(deviceSn))
                {
                    matchedGroup = currentGroups.FirstOrDefault(g => 
                        g.DeviceIdentifiers != null && g.DeviceIdentifiers.Contains(deviceSn));
                }

                if (matchedGroup != null)
                {
                    assignedRoom = $"room_{matchedGroup.Id}";
                    targetGroupId = matchedGroup.Id;
                    targetGroupName = matchedGroup.Name;
                }
                else
                {
                    assignedRoom = config.DefaultRoom;
                    targetGroupId = "default";
                    targetGroupName = "未分组默认房间";
                }
            }

            // 2. 身份与显示名称确定
            string identity;
            string displayName;

            if (isAdmin)
            {
                identity = "Admin_Console";
                displayName = "播控管理中心";
            }
            else
            {
                string sn = string.IsNullOrWhiteSpace(deviceSn) ? Guid.NewGuid().ToString("N")[..8] : deviceSn;
                bool isPcEditor = sn.StartsWith("EDITOR", StringComparison.OrdinalIgnoreCase)
                               || sn.StartsWith("PC", StringComparison.OrdinalIgnoreCase);

                if (isPcEditor)
                {
                    identity = sn.StartsWith("PC_", StringComparison.OrdinalIgnoreCase) ? sn : $"PC_{sn}";
                    displayName = sn.StartsWith("PC_", StringComparison.OrdinalIgnoreCase)
                        ? sn
                        : $"PC_{sn[^Math.Min(4, sn.Length)..]}";
                }
                else
                {
                    identity = $"Pico_{sn}";

                    // 查找设备别名（如 022）
                    var dev = _deviceManager.GetDevice(sn);
                    displayName = !string.IsNullOrWhiteSpace(dev?.Alias)
                        ? $"头显_{dev.Alias}"
                        : $"Pico_{sn[^Math.Min(4, sn.Length)..]}";
                }
            }

            // 3. 构造权限 Grants
            var grants = new LiveKitTokenGenerator.VideoGrants
            {
                Room = assignedRoom,
                RoomJoin = true,
                CanPublish = true,
                CanSubscribe = true,
                CanPublishData = true
            };

            // 4. 离线计算 JWT
            string token = LiveKitTokenGenerator.GenerateToken(
                config.ApiKey,
                config.ApiSecret,
                identity,
                displayName,
                grants,
                validForHours: 24
            );

            string host = Request.Host.Host;
            // 处理 localhost / 0.0.0.0
            if (host == "0.0.0.0" || host == "::") host = "127.0.0.1";

            return Ok(new VoiceTokenResponse
            {
                Success = true,
                ServerUrl = $"ws://{host}:{config.Port}",
                RoomName = assignedRoom,
                Token = token,
                Identity = identity,
                DisplayName = displayName,
                GroupId = targetGroupId,
                GroupName = targetGroupName,
                IsAdmin = isAdmin
            });
        }

        /// <summary>
        /// 管理员向指定组或全场下发语音/提醒广播
        /// </summary>
        [HttpPost("broadcast-alert")]
        public async Task<IActionResult> BroadcastAlert([FromBody] VoiceBroadcastRequest req)
        {
            if (string.IsNullOrWhiteSpace(req.Message))
            {
                return BadRequest(new { success = false, message = "广播文本内容不能为空" });
            }

            // 通过 SignalR 实时推送到所有或指定分组客户端
            await _hubContext.Clients.All.SendAsync("OnVoiceBroadcastAlert", new
            {
                targetGroupId = req.TargetGroupId,
                message = req.Message,
                type = req.Type,
                timestamp = DateTime.Now.ToString("HH:mm:ss")
            });

            return Ok(new { success = true, targetGroupId = req.TargetGroupId, message = req.Message });
        }

        /// <summary>
        /// 将广播提醒文本通过 Windows TTS 合成为 WAV 语音流，供管理端直接推流到 LiveKit 房间
        /// </summary>
        [HttpGet("tts")]
        public IActionResult SynthesizeTts([FromQuery] string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return BadRequest(new { success = false, message = "text 不能为空" });
            }

            try
            {
                byte[]? wavBytes = null;
                Exception? synthEx = null;

                var thread = new System.Threading.Thread(() =>
                {
                    string tempPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"tts_{Guid.NewGuid():N}.wav");
                    try
                    {
                        var voiceType = Type.GetTypeFromProgID("SAPI.SpVoice");
                        var streamType = Type.GetTypeFromProgID("SAPI.SpFileStream");
                        if (voiceType == null || streamType == null)
                        {
                            throw new InvalidOperationException("当前 Windows 系统未安装 SAPI 语音合成组件");
                        }

                        dynamic voice = Activator.CreateInstance(voiceType)!;
                        dynamic stream = Activator.CreateInstance(streamType)!;

                        // SSFMCreateForWrite = 3
                        stream.Open(tempPath, 3, false);
                        voice.AudioOutputStream = stream;
                        voice.Rate = 0;
                        voice.Volume = 100;
                        voice.Speak(text, 0);
                        stream.Close();

                        wavBytes = System.IO.File.ReadAllBytes(tempPath);
                    }
                    catch (Exception ex)
                    {
                        synthEx = ex;
                    }
                    finally
                    {
                        try { if (System.IO.File.Exists(tempPath)) System.IO.File.Delete(tempPath); } catch { }
                    }
                });
                thread.SetApartmentState(System.Threading.ApartmentState.STA);
                thread.Start();
                thread.Join(15000);

                if (synthEx != null || wavBytes == null || wavBytes.Length == 0)
                {
                    return StatusCode(500, new { success = false, message = synthEx?.Message ?? "TTS 合成超时或为空" });
                }

                return File(wavBytes, "audio/wav");
            }
            catch (Exception ex)
            {
                return StatusCode(500, new { success = false, message = ex.Message });
            }
        }

        /// <summary>
        /// 手动重启语音核心服务
        /// </summary>
        [HttpPost("restart")]
        public async Task<IActionResult> RestartService()
        {
            _voiceHost.Stop();
            await Task.Delay(800);
            _voiceHost.StartServerProcess();
            bool ok = await _voiceHost.CheckHealthAsync();
            return Ok(new { success = ok, isRunning = ok });
        }
    }
}
