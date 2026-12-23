using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace InstanceUtils.Utils.Identification
{
    /// <summary>
    /// Manages and maintains unique identification for torch instances.
    /// </summary>
    public class InstanceIdentification
    {
        private string _BaseDir;

        private Guid? _InstanceID = null; 

        public InstanceIdentification(string BaseDir) { _BaseDir = BaseDir; }

        /// <summary>Uses an ID that was decided elsewhere, such as by the manager.</summary>
        public InstanceIdentification(Guid instanceId) { _InstanceID = instanceId; }

        public Guid InstanceID
        {
            get
            {
                if (_InstanceID == null)
                    Initialize();
                return _InstanceID.Value;
            }
        }


        public void Initialize()
        {
            _InstanceID ??= GetInstanceID();
        }

        /// <summary>The ID stored in a folder, or null when no server has run from it yet. Creates nothing.</summary>
        public static Guid? ReadExisting(string baseDir)
        {
            var filePath = Path.Combine(baseDir, "Instance.id");
            return File.Exists(filePath) && Guid.TryParse(File.ReadAllText(filePath).Trim(), out var id) ? id : (Guid?)null;
        }

        public Guid GetInstanceID()
        {
            Directory.CreateDirectory(_BaseDir);

            var filePath = Path.Combine(_BaseDir, $"Instance.id");

            // Load existing ID
            if (ReadExisting(_BaseDir) is Guid existing)
                return existing;

            // Create new ID
            var newGuid = Guid.NewGuid();

            File.WriteAllText(filePath, newGuid.ToString());
            return newGuid;
        }

    }
}
