using UnityEngine;

namespace KksJigglePhysics
{
    internal static class JiggleDebugOverlay
    {
        private static Material _material;
        public static bool ShowAnimated = true;
        public static bool ShowSimulation = true;
        public static bool ShowWorking = true;
        public static bool ShowLinks = true;
        public static bool ShowRadius = true;

        public static void Draw(JiggleRuntime runtime)
        {
            if (runtime == null || !EnsureMaterial())
                return;
            _material.SetPass(0);
            GL.PushMatrix();
            GL.MultMatrix(Matrix4x4.identity);
            GL.Begin(GL.LINES);
            for (int c = 0; c < runtime.Characters.Count; c++)
            {
                JiggleCharacterBinding character = runtime.Characters[c];
                if (character == null || !character.Enabled)
                    continue;
                for (int i = 0; i < character.Particles.Count; i++)
                {
                    JiggleParticle particle = character.Particles[i];
                    if (particle == null)
                        continue;
                    if (ShowLinks && particle.Parent != null)
                    {
                        DrawLine(particle.Parent.Pose, particle.Pose, new Color(0.25f, 0.95f, 0.45f, 0.9f));
                        DrawLine(particle.Parent.Position, particle.Position,
                            particle.HadCollision ? new Color(1f, 0.32f, 0.18f, 0.95f) : new Color(0.9f, 0.25f, 0.95f, 0.95f));
                    }
                    if (ShowAnimated)
                    {
                        DrawMarker(particle.Pose, 0.018f, new Color(0.25f, 0.95f, 0.45f, 1f));
                        DrawLine(particle.AnimatedPosition, particle.SimulatedPosition,
                            new Color(0.35f, 0.65f, 1f, 0.8f));
                    }
                    if (ShowWorking)
                        DrawMarker(particle.Working, 0.012f, new Color(1f, 0.65f, 0.2f, 0.95f));
                    if (ShowSimulation)
                        DrawMarker(particle.Position, 0.024f,
                            particle.HadCollision ? new Color(1f, 0.32f, 0.18f, 1f) : new Color(0.9f, 0.25f, 0.95f, 1f));
                    if (ShowRadius && particle.Settings.CollisionRadius > 0f)
                        DrawMarker(particle.Position, Mathf.Max(0.006f, particle.Settings.CollisionRadius), new Color(1f, 0.55f, 0.15f, 0.55f));
                }
            }
            GL.End();
            GL.PopMatrix();
        }

        private static void DrawLine(Vector3 from, Vector3 to, Color color)
        {
            GL.Color(color);
            GL.Vertex(from);
            GL.Vertex(to);
        }

        private static void DrawMarker(Vector3 position, float size, Color color)
        {
            GL.Color(color);
            GL.Vertex(position - Vector3.right * size);
            GL.Vertex(position + Vector3.right * size);
            GL.Vertex(position - Vector3.up * size);
            GL.Vertex(position + Vector3.up * size);
            GL.Vertex(position - Vector3.forward * size);
            GL.Vertex(position + Vector3.forward * size);
        }

        public static void Destroy()
        {
            if (_material != null)
                Object.Destroy(_material);
            _material = null;
        }

        private static bool EnsureMaterial()
        {
            if (_material != null)
                return true;
            Shader shader = Shader.Find("Hidden/Internal-Colored");
            if (shader == null)
                return false;
            _material = new Material(shader);
            _material.hideFlags = HideFlags.HideAndDontSave;
            _material.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            _material.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            _material.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
            _material.SetInt("_ZWrite", 0);
            return true;
        }
    }
}
