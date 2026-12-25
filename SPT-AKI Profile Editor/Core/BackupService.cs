using SPT_AKI_Profile_Editor.Core.HelperClasses;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SPT_AKI_Profile_Editor.Core.ProfileClasses;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace SPT_AKI_Profile_Editor.Core
{
    public class BackupService : BindableEntity
    {
        private readonly string backupFolder;

        private IEnumerable<BackupFile> backupList;

        public BackupService(string backupFolder)
        {
            this.backupFolder = backupFolder;
            if (!Directory.Exists(backupFolder))
            {
                DirectoryInfo dir = new(backupFolder);
                dir.Create();
            }
        }

        public bool HasBackups => BackupList != null && BackupList.Any();

        public IEnumerable<BackupFile> BackupList
        {
            get => backupList;
            set
            {
                backupList = value;
                OnPropertyChanged(nameof(BackupList));
                OnPropertyChanged(nameof(HasBackups));
            }
        }

        public static void RestoreBackup(string file, string destPath = null)
        {
            bool current = string.IsNullOrEmpty(destPath);
            if (current)
                destPath = Path.Combine(AppData.AppSettings.ServerPath, AppData.AppSettings.DirsList[SPTServerDir.profiles], AppData.AppSettings.DefaultProfile);
            byte[] content = File.ReadAllBytes(file);
            string source = File.ReadAllText(destPath);
            if (current) AppData.Profile.EnsureUnchanged(destPath, source);
            try
            {
                using var reader = new StreamReader(new MemoryStream(content));
                var backup = JObject.Parse(reader.ReadToEnd(), new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                var live = JObject.Parse(source);
                var pmc = backup["characters"]?["pmc"] as JObject;
                var target = live["characters"]?["pmc"] as JObject;
                if (pmc == null || target == null || string.IsNullOrWhiteSpace((string)pmc["_id"]) ||
                    (string)pmc["_id"] != (string)target["_id"] || (string)pmc["aid"] != (string)target["aid"])
                    throw new InvalidDataException("备份缺少角色标识或不属于当前角色，未覆盖存档。");
                var candidate = backup.ToObject<Profile>();
                if (candidate.IsProfileEmpty || candidate.Characters.Pmc.Inventory?.Items?.Length is not > 0 ||
                    candidate.Characters.Scav?.Inventory?.Items == null || candidate.Characters.Scav.Info == null ||
                    candidate.Characters.Pmc.Skills?.Common == null || candidate.Characters.Scav.Skills?.Common == null ||
                    candidate.Characters.Pmc.Health?.BodyParts == null || candidate.Characters.Pmc.Hideout?.Areas == null)
                    throw new InvalidDataException("备份缺少必要的角色数据，未覆盖存档。");
            }
            catch (Exception ex) when (ex is JsonException or InvalidCastException or ArgumentException or InvalidOperationException)
            {
                throw new InvalidDataException("无法解析备份或当前存档，未覆盖存档。", ex);
            }
            if (current) AppData.BackupService.CreateBackup(destPath);
            if (File.ReadAllText(destPath) != source)
                throw new IOException("还原期间存档发生变化，请重新载入。");
            FileCommit.Write(destPath, content);
        }

        public void LoadBackupsList(string profile = null)
        {
            if (string.IsNullOrEmpty(profile) && !string.IsNullOrEmpty(AppData.AppSettings.DefaultProfile))
                profile = Path.GetFileNameWithoutExtension(AppData.AppSettings.DefaultProfile);
            List<BackupFile> backups = [];
            if (!string.IsNullOrEmpty(profile) && Directory.Exists(Path.Combine(backupFolder, profile)))
            {
                foreach (var bk in Directory.GetFiles(Path.Combine(backupFolder, profile), "*.json")
                             .Where(x => Path.GetFileName(x).StartsWith(profile + "-backup-", StringComparison.OrdinalIgnoreCase)))
                {
                    try
                    {
                        backups.Add(new BackupFile
                        {
                            Path = bk,
                            Date = DateTime.ParseExact(Path.GetFileNameWithoutExtension(bk)[(profile.Length + 8)..],
                            ["dd-MM-yyyy-HH-mm-ss", "dd-MM-yyyy-HH-mm-ss-fffffff"],
                            CultureInfo.InvariantCulture, DateTimeStyles.None)
                        });
                    }
                    catch (Exception ex) { Logger.Log($"Backup file ({bk}) loading error: {ex.Message}"); }
                }
            }
            BackupList = backups.OrderByDescending(x => x.Date);
        }

        public void CreateBackup(string sourcePath = null)
        {
            if (string.IsNullOrEmpty(sourcePath))
                sourcePath = Path.Combine(AppData.AppSettings.ServerPath, AppData.AppSettings.DirsList[SPTServerDir.profiles], AppData.AppSettings.DefaultProfile);
            string destFolder = Path.Combine(backupFolder,
                Path.GetFileNameWithoutExtension(sourcePath));
            if (!Directory.Exists(destFolder))
            {
                DirectoryInfo dir = new(destFolder);
                dir.Create();
            }
            string destPath = Path.Combine(destFolder, $"{Path.GetFileNameWithoutExtension(sourcePath)}-backup-{DateTime.Now:dd-MM-yyyy-HH-mm-ss-fffffff}.json");
            File.Copy(sourcePath, destPath);
        }

        public void RemoveBackup(string file)
        {
            if (File.Exists(file))
                File.Delete(file);
            LoadBackupsList();
        }
    }
}
