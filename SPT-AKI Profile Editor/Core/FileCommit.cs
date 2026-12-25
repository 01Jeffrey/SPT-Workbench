using System;
using System.IO;
using System.Text;

namespace SPT_AKI_Profile_Editor.Core
{
    internal static class FileCommit
    {
        // A failed rename must leave the existing file in place.
        public static void Write(string path, string content)
            => Write(path, Encoding.UTF8.GetBytes(content));

        public static void Write(string path, byte[] content)
        {
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temp, content);
                File.Move(temp, path, true);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }
    }
}
