using InstanceUtils.Utils;

namespace InstanceUtils.Services.Networking
{
    public class CliMessage
    {
        /// <summary>The command to run. When it is empty, the server only answers with its name.</summary>
        public string[] Command { get; set; }
        public string Result { get; set; }
        public string ServerName { get; set; }

        public byte[] Serialize() => SerializationUtils.ToJson(this);

        public static CliMessage Deserialize(byte[] data) => SerializationUtils.FromJson<CliMessage>(data);
    }
}
