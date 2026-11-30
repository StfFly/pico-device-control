using System;
using System.Collections.Generic;

namespace PicoManager.Server.Models
{
    public class VoiceConfig
    {
        public bool Enabled { get; set; } = true;
        public int Port { get; set; } = 7880;
        public int TcpPort { get; set; } = 7881;
        public int UdpPortStart { get; set; } = 50000;
        public int UdpPortEnd { get; set; } = 60000;
        public string ApiKey { get; set; } = "devkey";
        public string ApiSecret { get; set; } = "secret";
        public string DefaultRoom { get; set; } = "room_main_arena";
    }

    public class VoiceTokenResponse
    {
        public bool Success { get; set; }
        public string ServerUrl { get; set; } = string.Empty;
        public string RoomName { get; set; } = string.Empty;
        public string Token { get; set; } = string.Empty;
        public string Identity { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string GroupId { get; set; } = string.Empty;
        public string GroupName { get; set; } = string.Empty;
        public bool IsAdmin { get; set; }
        public string Error { get; set; } = string.Empty;
    }

    public class VoiceStatusResponse
    {
        public bool Enabled { get; set; }
        public bool IsRunning { get; set; }
        public int Port { get; set; }
        public string ServerUrl { get; set; } = string.Empty;
        public List<VoiceRoomInfo> Rooms { get; set; } = new();
        public int ActiveParticipantCount { get; set; }
        public string Version { get; set; } = "1.13.11";
    }

    public class VoiceRoomInfo
    {
        public string RoomName { get; set; } = string.Empty;
        public string GroupId { get; set; } = string.Empty;
        public string GroupName { get; set; } = string.Empty;
        public int ParticipantCount { get; set; }
        public List<string> Participants { get; set; } = new();
    }

    public class VoiceBroadcastRequest
    {
        public string? TargetGroupId { get; set; } // null or empty for All
        public string? RoomName { get; set; }
        public string Message { get; set; } = string.Empty;
        public string Type { get; set; } = "alert"; // "alert", "reminder", "countdown"
    }
}
