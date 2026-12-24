using System;
using System.Collections.Generic;
using System.Text;

namespace Torch2.API.DTOs.Logs
{
    /// <remarks>Texts that weren't sent stay null.</remarks>
    public class LogLine
    {
        public string InstanceName { get; set; } = null!;
        public string LoggerName { get; set; } = null!;
        public string Level { get; set; } = null!;
        public string Message { get; set; } = null!;
        public DateTime Timestamp { get; set; }
    }
}
