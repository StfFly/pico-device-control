using System;
using System.Security.Cryptography;
using System.Text;

namespace PicoManager.Server.Native
{
    /// <summary>
    /// 纯 C# 原生实现的 LiveKit Access Token 离线生成器。
    /// 不依赖任何外部网络请求与第三方鉴权服务，毫秒级离线签发 JWT。
    /// 遵循 LiveKit 官方标准的 AccessToken 结构规范。
    /// </summary>
    public static class LiveKitTokenGenerator
    {
        public class VideoGrants
        {
            public string Room { get; set; } = "lbvr_main_arena";
            public bool RoomJoin { get; set; } = true;
            public bool CanPublish { get; set; } = true;
            public bool CanSubscribe { get; set; } = true;
            public bool CanPublishData { get; set; } = true;
            public bool Hidden { get; set; } = false;
            public bool Recorder { get; set; } = false;
        }

        /// <summary>
        /// 创建并签名一个用于加入 LiveKit 局域网房间的 JWT Token
        /// </summary>
        /// <param name="apiKey">LiveKit 服务端配置中的 API Key</param>
        /// <param name="apiSecret">LiveKit 服务端配置中的 API Secret</param>
        /// <param name="identity">用户唯一标识（如头显 SN、Admin_Coach）</param>
        /// <param name="name">显示名称（如 "头显 022"、"管理中心总控"）</param>
        /// <param name="grants">音视频权限</param>
        /// <param name="validForHours">有效时长（小时）</param>
        /// <returns>可以直接传给 LiveKit Client 的 JWT 字符串</returns>
        public static string GenerateToken(
            string apiKey, 
            string apiSecret, 
            string identity, 
            string? name = null, 
            VideoGrants? grants = null, 
            int validForHours = 24)
        {
            grants ??= new VideoGrants();
            name ??= identity;

            // 1. JWT Header
            string headerJson = "{\"alg\":\"HS256\",\"typ\":\"JWT\"}";
            string headerBase64 = Base64UrlEncode(Encoding.UTF8.GetBytes(headerJson));

            // 2. JWT Payload
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            long exp = now + (validForHours * 3600);

            string videoJson = $"{{\"room\":\"{EscapeJson(grants.Room)}\"," +
                               $"\"roomJoin\":{(grants.RoomJoin ? "true" : "false")}," +
                               $"\"canPublish\":{(grants.CanPublish ? "true" : "false")}," +
                               $"\"canSubscribe\":{(grants.CanSubscribe ? "true" : "false")}," +
                               $"\"canPublishData\":{(grants.CanPublishData ? "true" : "false")}," +
                               $"\"hidden\":{(grants.Hidden ? "true" : "false")}," +
                               $"\"recorder\":{(grants.Recorder ? "true" : "false")}}}";

            string payloadJson = $"{{\"iss\":\"{EscapeJson(apiKey)}\"," +
                                 $"\"sub\":\"{EscapeJson(identity)}\"," +
                                 $"\"name\":\"{EscapeJson(name)}\"," +
                                 $"\"nbf\":{now - 10}," +
                                 $"\"exp\":{exp}," +
                                 $"\"video\":{videoJson}}}";

            string payloadBase64 = Base64UrlEncode(Encoding.UTF8.GetBytes(payloadJson));

            // 3. HMAC-SHA256 签名
            string stringToSign = $"{headerBase64}.{payloadBase64}";
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(apiSecret));
            byte[] signatureBytes = hmac.ComputeHash(Encoding.UTF8.GetBytes(stringToSign));
            string signatureBase64 = Base64UrlEncode(signatureBytes);

            return $"{stringToSign}.{signatureBase64}";
        }

        private static string Base64UrlEncode(byte[] input)
        {
            string output = Convert.ToBase64String(input);
            output = output.Split('=')[0]; // 去除末尾的 '='
            output = output.Replace('+', '-'); // URL 安全字符替换
            output = output.Replace('/', '_');
            return output;
        }

        private static string EscapeJson(string str)
        {
            if (string.IsNullOrEmpty(str)) return "";
            return str.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }
}
