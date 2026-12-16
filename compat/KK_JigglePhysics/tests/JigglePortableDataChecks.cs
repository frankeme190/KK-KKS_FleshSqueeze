using System;
using System.IO;
using System.Reflection;
using System.Text;
using KksJigglePhysics;

public static class JigglePortableDataChecks
{
    private static int _checks;
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
        _checks++;
    }

    public static int Run(string directory, string input)
    {
        _checks = 0;
        Directory.CreateDirectory(directory);
        JiggleSceneState expected = Fixture();
        JiggleSceneState actual = JigglePersistenceJson.Deserialize<JiggleSceneState>(
            input == null ? JigglePersistenceJson.Serialize(expected) : File.ReadAllText(Path.Combine(input, "scene-v6.json")));
        Compare(expected, actual, "Scene");
        for (int i = 0; i < actual.Characters.Length; i++)
            for (int j = 0; j < actual.Characters[i].Renderers.Length; j++)
            {
                var settings = actual.Characters[i].Renderers[j].Settings;
                settings.Normalize();
                Check(settings.MaxProcessedVertices == 150000, "Host limit never truncates a portable saved budget");
            }
        File.WriteAllText(Path.Combine(directory, "scene-v6.json"), JigglePersistenceJson.Serialize(actual), new UTF8Encoding(false));

        var defaults = JigglePersistenceJson.Deserialize<JiggleSceneState>("{\"Version\":6}");
        Check(defaults.Characters.Length == 0 && defaults.Enabled, "Missing V6 fields retain constructor defaults");
        var empty = JigglePersistenceJson.Deserialize<JiggleSceneState>("{\"Version\":6,\"Characters\":null}");
        Check(empty.Characters == null, "Explicit null is preserved rather than silently substituted");
        bool rejected = false;
        try { JigglePersistenceJson.Deserialize<JiggleSceneState>("{broken"); }
        catch (FormatException) { rejected = true; }
        Check(rejected, "Malformed scene is rejected");
        rejected = false;
        try { JigglePersistenceJson.Serialize(new JiggleBoneParameterData { Gravity = float.NaN }); }
        catch (FormatException) { rejected = true; }
        Check(rejected, "Non-finite values are rejected");

        JiggleBonePresetManager.Initialize(directory);
        JiggleBoneParameterPreset preset;
        JiggleBoneSettings loaded;
        string error;
        var parameters = expected.Characters[0].Bones[3].Parameters;
        if (input == null)
        {
            Check(JiggleBonePresetManager.Save("preset-v1.json", "兼容预设 \"腰带\"", "中文、换行\n正文", parameters.ToSettings(), false, out error), "Preset file export: " + error);
        }
        else
            File.Copy(Path.Combine(input, "preset-v1.json"), Path.Combine(directory, "preset-v1.json"), true);
        Check(JiggleBonePresetManager.Load("preset-v1.json", out preset, out loaded, out error), "Preset file import: " + error);
        Check(preset.Version == 1 && preset.Name == "兼容预设 \"腰带\"" && preset.Description == "中文、换行\n正文", "UTF-8 preset metadata is exact");
        Compare(parameters, JiggleBoneParameterData.FromSettings(loaded), "Preset.Parameters");
        Check(JiggleBonePresetManager.Save("preset-v1.json", preset.Name, preset.Description, loaded, true, out error), "Atomic preset overwrite: " + error);
        Check(!JiggleBonePresetManager.Save("../outside", "unsafe", "", loaded, false, out error), "Preset export rejects path traversal");
        return _checks;
    }

    private static JiggleSceneState Fixture()
    {
        var scene = new JiggleSceneState { Enabled = false, Characters = new JiggleCharacterRecord[2] };
        for (int c = 0; c < scene.Characters.Length; c++)
        {
            var character = scene.Characters[c] = new JiggleCharacterRecord
            {
                StudioObjectId = 42 + c, Enabled = c != 0, DisplayName = "角色 \"KK/KKS\"\n" + c,
                OnlyMarkedColliders = false, CollisionLayerMask = 0x13579,
                BlenderSimulationRate = c == 0 ? JiggleFrameRate.Hz20 : JiggleFrameRate.Hz30,
                RendererOutputRate = c == 0 ? JiggleFrameRate.Hz30 : JiggleFrameRate.Hz60,
                GravityX = .125f, GravityY = -7.333333f, GravityZ = -.5f,
                WindX = -.25f, WindY = .33333334f, WindZ = .7f, WindEnabled = true,
                WindSpeed = .8f, WindTurbulence = 1.5f, WindEvolution = .17f,
                TeleportDistance = 6.75f, TeleportAngle = 123f, TeleportScaleRatio = 1.75f,
                Bones = new JiggleBoneRecord[4], Renderers = new JiggleRendererRecord[3]
            };
            for (int b = 0; b < character.Bones.Length; b++)
                character.Bones[b] = new JiggleBoneRecord
                {
                    BonePath = "BodyTop[0]/骨骼[" + b + "]",
                    Parameters = new JiggleBoneParameterData
                    {
                        Enabled = (b & 1) == 0, RootElasticity = .12f, AngleElasticity = .99999994f,
                        LengthElasticity = .35f, ElasticitySoften = .3f, Gravity = -.75f,
                        Blend = .62f, AirDrag = .1f, Friction = .37f, CollisionRadius = 1e-7f,
                        Connected = (JiggleAutoBool)(b % 3), InheritRotation = (JiggleAutoBool)(2 - b % 3),
                        TailMode = (JiggleTailMode)b, TailDirectionX = -.37f, TailDirectionY = .56f,
                        TailDirectionZ = .25f, TailLength = .125f
                    }
                };
            for (int r = 0; r < character.Renderers.Length; r++)
                character.Renderers[r] = new JiggleRendererRecord
                {
                    RendererPath = "BodyTop[0]/o_body[" + r + "]", RendererKind = r % 2,
                    Settings = new JiggleRendererSettings
                    {
                        Enabled = r != 0, RenderMode = (JiggleRenderMode)r, RecalculateNormals = true,
                        SubdivisionLevel = r, WeightSmoothing = (JiggleWeightSmoothingMode)r,
                        SmoothingIterations = r + 1, SmoothingStrength = .33f, SeamMode = (JiggleSeamMode)r,
                        PreserveDominantBone = false, MaxProcessedVertices = 150000
                    }
                };
        }
        return scene;
    }

    private static void Compare(object expected, object actual, string path)
    {
        Check((expected == null) == (actual == null), path + " null identity");
        if (expected == null) return;
        Type type = expected.GetType();
        if (type.IsPrimitive || type.IsEnum || type == typeof(string))
        {
            Check(expected.Equals(actual), path + " exact value: " + expected + " / " + actual);
            return;
        }
        Array left = expected as Array, right = actual as Array;
        if (left != null)
        {
            Check(right != null && left.Length == right.Length, path + " array length");
            for (int i = 0; i < left.Length; i++) Compare(left.GetValue(i), right.GetValue(i), path + "[" + i + "]");
            return;
        }
        foreach (FieldInfo field in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
            Compare(field.GetValue(expected), field.GetValue(actual), path + "." + field.Name);
    }
}
