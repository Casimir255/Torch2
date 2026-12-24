using System;

namespace Torch2.API.DTOs.Chat
{
    /// <remarks>Texts that weren't sent stay null.</remarks>
    public class ChatMessage
    {
        public string InstanceName { get; set; } = null!;
        public ulong SteamId { get; set; }
        public string DisplayName { get; set; } = null!;
        public string Message { get; set; } = null!;
        public DateTime Timestamp { get; set; }
        public string Channel { get; set; } = null!;
        public string? Target { get; set; }
    }
}
