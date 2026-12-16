using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace KksJigglePhysics
{
    internal static class JiggleBonePresetManager
    {
        private static readonly Encoding Utf8 = new UTF8Encoding(false);
        private static string _directory = string.Empty;

        public static string DirectoryPath { get { return _directory; } }

        public static void Initialize(string directory)
        {
            _directory = directory ?? string.Empty;
            Directory.CreateDirectory(_directory);
        }

        public static bool Save(
            string fileName,
            string displayName,
            string description,
            JiggleBoneSettings settings,
            bool overwrite,
            out string error)
        {
            error = null;
            if (settings == null)
            {
                error = "Bone settings are required.";
                return false;
            }
            if (!settings.TryValidate(out error))
                return false;
            string path;
            if (!TryResolvePath(fileName, out path, out error))
                return false;
            if (File.Exists(path) && !overwrite)
            {
                error = "A preset with this file name already exists.";
                return false;
            }
            JiggleBoneParameterPreset preset = new JiggleBoneParameterPreset
            {
                Name = JiggleLegacyMath.IsNullOrWhiteSpace(displayName)
                    ? Path.GetFileNameWithoutExtension(path)
                    : displayName.Trim(),
                Description = description == null ? string.Empty : description.Trim(),
                Parameters = JiggleBoneParameterData.FromSettings(settings)
            };
            string temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                Directory.CreateDirectory(_directory);
                File.WriteAllText(temporary, JigglePersistenceJson.Serialize(preset), Utf8);
                if (File.Exists(path))
                    File.Replace(temporary, path, null);
                else
                    File.Move(temporary, path);
                return true;
            }
            catch (Exception ex)
            {
                TryDeleteTemporary(temporary);
                error = "Preset save failed: " + ex.Message;
                return false;
            }
        }

        public static bool Load(string fileName, out JiggleBoneParameterPreset preset, out JiggleBoneSettings settings, out string error)
        {
            preset = null;
            settings = null;
            string path;
            if (!TryResolvePath(fileName, out path, out error))
                return false;
            if (!File.Exists(path))
            {
                error = "Preset file does not exist.";
                return false;
            }
            try
            {
                preset = JigglePersistenceJson.Deserialize<JiggleBoneParameterPreset>(File.ReadAllText(path, Utf8));
                if (preset == null || preset.Version != JiggleBoneParameterPreset.CurrentVersion || preset.Parameters == null)
                    throw new FormatException("Unsupported or incomplete preset schema.");
                settings = preset.Parameters.ToSettings();
                if (!settings.TryValidate(out error))
                    throw new FormatException(error);
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                preset = null;
                settings = null;
                error = "Preset load failed: " + ex.Message;
                return false;
            }
        }

        public static bool GetPresetInfos(List<JiggleBonePresetInfo> output, out string error)
        {
            if (output == null)
            {
                error = "Preset output list is required.";
                return false;
            }
            output.Clear();
            try
            {
                Directory.CreateDirectory(_directory);
                string[] files = Directory.GetFiles(_directory, "*.json", SearchOption.TopDirectoryOnly);
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < files.Length; i++)
                {
                    string fileName = Path.GetFileName(files[i]);
                    JiggleBoneParameterPreset preset;
                    JiggleBoneSettings settings;
                    string loadError;
                    bool valid = Load(fileName, out preset, out settings, out loadError);
                    output.Add(new JiggleBonePresetInfo
                    {
                        FileName = fileName,
                        Name = valid && !JiggleLegacyMath.IsNullOrWhiteSpace(preset.Name)
                            ? preset.Name : Path.GetFileNameWithoutExtension(fileName),
                        Description = valid ? preset.Description ?? string.Empty : string.Empty,
                        IsValid = valid,
                        Error = valid ? string.Empty : loadError
                    });
                }
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                error = "Preset directory scan failed: " + ex.Message;
                return false;
            }
        }

        public static bool Exists(string fileName)
        {
            string path;
            string error;
            return TryResolvePath(fileName, out path, out error) && File.Exists(path);
        }

        public static bool Delete(string fileName, out string error)
        {
            string path;
            if (!TryResolvePath(fileName, out path, out error))
                return false;
            try
            {
                if (!File.Exists(path))
                {
                    error = "Preset file does not exist.";
                    return false;
                }
                File.Delete(path);
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                error = "Preset delete failed: " + ex.Message;
                return false;
            }
        }

        private static bool TryResolvePath(string fileName, out string path, out string error)
        {
            path = null;
            if (JiggleLegacyMath.IsNullOrWhiteSpace(_directory))
            {
                error = "Preset manager is not initialized.";
                return false;
            }
            if (JiggleLegacyMath.IsNullOrWhiteSpace(fileName))
            {
                error = "Preset file name is empty.";
                return false;
            }
            string name = fileName.Trim();
            if (!name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                name += ".json";
            if (!string.Equals(name, Path.GetFileName(name), StringComparison.Ordinal)
                || JiggleLegacyMath.IsNullOrWhiteSpace(Path.GetFileNameWithoutExtension(name))
                || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                error = "Preset file name must be a simple file name inside the preset directory.";
                return false;
            }
            path = Path.Combine(_directory, name);
            error = null;
            return true;
        }

        private static void TryDeleteTemporary(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                    File.Delete(path);
            }
            catch
            {
            }
        }
    }
}
