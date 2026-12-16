using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace FleshSqueeze.UI
{
    // DrawRenderer uses Unity's current renderer pose. Browsing needs no mesh clone,
    // BakeMesh, signature, solver, skin matrices or picking BVH.
    public sealed class SelectionPreview : IDisposable
    {
        Renderer selected;
        Material material;
        CommandBuffer commands;
        public void ClearSelection()
        {
            selected = null;
        }

        public void Clear()
        {
            selected = null;
            if (commands != null)
                commands.Clear();
        }

        public void Select(Renderer renderer)
        {
            selected = renderer;
        }

        public void Render(Camera camera)
        {
            if (selected == null || camera == null || camera != Camera.main)
                return;
            if (material == null)
            {
                var shader = Shader.Find("Hidden/Internal-Colored");
                if (shader == null)
                    return;
                material = new Material(shader)
                {
                    name = "FleshSqueeze selection",
                    hideFlags = HideFlags.HideAndDontSave
                };
                material.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                material.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                material.SetInt("_Cull", (int)CullMode.Off);
                material.SetInt("_ZWrite", 0);
                material.SetInt("_ZTest", (int)CompareFunction.LessEqual);
                material.SetColor("_Color", new Color(1, .52f, .48f, .24f));
                commands = new CommandBuffer
                {
                    name = "FleshSqueeze selected mesh"
                };
            }

            var mesh = Runtime.MeshData.Get(selected);
            if (mesh == null)
                return;
            commands.Clear();
            for (int sub = 0; sub < mesh.subMeshCount; sub++)
                commands.DrawRenderer(selected, material, sub, 0);
            Graphics.ExecuteCommandBuffer(commands);
        }

        public void Dispose()
        {
            if (commands != null)
                commands.Release();
            if (material != null)
                UiKit.Destroy(material);
        }
    }
}
