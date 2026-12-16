using System;
using FleshSqueeze.Core;
using FleshSqueeze.Runtime;
using FleshSqueeze.UI;
using UnityEngine;
using Object = UnityEngine.Object;

public static class UnityPreviewTests
{
    public static void Run(Camera camera, RenderTexture texture, Action<bool, string> check)
    {
        var go = new GameObject("idle native preview fixture");
        var bone = new GameObject("idle preview bone").transform;
        bone.SetParent(go.transform, false);
        var source = go.AddComponent<SkinnedMeshRenderer>();
        var mesh = new Mesh { name = "idle preview quad" };
        mesh.vertices = new[] { new Vector3(-1,-1,0), new Vector3(1,-1,0), new Vector3(1,1,0), new Vector3(-1,1,0) };
        mesh.triangles = new[] { 0,2,1,0,3,2 };
        mesh.RecalculateNormals();
        mesh.bindposes = new[] { Matrix4x4.identity };
        mesh.boneWeights = new[] { Weight(), Weight(), Weight(), Weight() };
        var delta = new[] { Vector3.up * .08f, Vector3.up * .08f, Vector3.up * .08f, Vector3.up * .08f };
        mesh.AddBlendShapeFrame("preview native shape", 100, delta, new Vector3[4], new Vector3[4]);
        source.sharedMesh = mesh;
        source.bones = new[] { bone };
        source.rootBone = bone;
        source.sharedMaterial = new Material(Shader.Find("Unlit/Color"));
        source.sharedMaterial.color = Color.gray;
        source.localBounds = new Bounds(Vector3.zero, Vector3.one * 4);
        var material = source.sharedMaterial;
        var handle = new MeshHandle(source) { Target = true, PickNeeded = false };
        handle.Capture();
        handle.ApplyFixed(new[] { new V3(0,0,.01f), new V3(0,0,.01f), new V3(0,0,.01f), new V3(0,0,.01f) });
        var originalOutput = source.sharedMesh;
        var values = new[] { .65f,.65f,.65f,.65f };
        var overlay = new Overlay { Handle = handle, Values = values, Mode = 1, Wireframe = false };
        Camera.CameraCallback draw = c => overlay.Render(c);
        var expected = new Mesh();
        var actual = new Mesh();
        var pixel = new Texture2D(1,1,TextureFormat.RGBA32,false);
        var oldActive = RenderTexture.active;
        bool registered = false;
        var poseOwner = new object();
        try
        {
            float before = Read(camera, texture, pixel).g;
            var demand = new PreviewDemand();
            demand.Use(handle, false);
            handle.CaptureDisplayOnly(true);
            Camera.onPostRender += draw;
            float after = Read(camera, texture, pixel).g;
#if KK
            check(!overlay.NativeActive && handle.DisplayNeeded && !handle.PickNeeded, "Unity 5.6 uses accurate display-only fallback");
#else
            check(overlay.NativeActive && overlay.NativeRenderer != null, "idle skinned overlay uses native renderer");
#endif
            check(Math.Abs(after - before) > .1f, "native skinned heatmap renders actual rainbow pixels: " + before + " -> " + after);
            int originalBakes = handle.SamplerBakes, originalSkins = handle.SkinPreparations, originalBvh = handle.InputBvhRefits;
            int builds = overlay.NativeBuilds, uploads = overlay.NativeGeometryUploads, colors = overlay.ColorUploads;
            for (int i = 0; i < 8; i++)
            {
                bone.localRotation = Quaternion.Euler(i * 2, i * 3, i);
                source.SetBlendShapeWeight(0, i * 12);
                go.transform.localScale = i < 4 ? new Vector3(1.2f,.9f,1.4f) : new Vector3(-1.2f,.9f,1.4f);
                handle.CaptureDisplayOnly(true);
                overlay.UpdateMeshes();
                source.BakeMesh(expected);
#if KK
                var ev = originalOutput.vertices;
                var posed = go.transform.worldToLocalMatrix * bone.localToWorldMatrix * mesh.bindposes[0];
                for (int v = 0; v < ev.Length; v++) ev[v] = posed.MultiplyPoint3x4(ev[v] + delta[v] * (source.GetBlendShapeWeight(0)/100));
                var pv = MeshData.V(handle.DisplayPositions);
                check(Error(ev, pv) < 5e-6f, "display-only fallback matches signed/nonuniform scale and shapes: " + i + " error=" + Error(ev,pv) + " expected=" + ev[0] + " actual=" + pv[0]);
#else
                overlay.NativeRenderer.BakeMesh(actual);
                check(Error(expected.vertices, actual.vertices) < 5e-6f, "native preview matches animated output, shapes and signed/nonuniform scale: " + i);
#endif
                check(source.sharedMesh == originalOutput && source.sharedMaterial == material, "native preview retains source mesh/material: " + i);
            }
            check(handle.SamplerBakes == originalBakes && handle.SkinPreparations == originalSkins && handle.InputBvhRefits == originalBvh, "idle preview never prepares solver input or inverse skinning");
            check(overlay.NativeBuilds == builds && overlay.NativeGeometryUploads == uploads && overlay.ColorUploads == colors && overlay.WireIndices == 0, "pose-only native preview has no geometry/colors/hidden wire uploads or rebuilds");
            overlay.Mode = 2;
            overlay.UpdateMeshes();
            check(overlay.WireIndices == 10, "line mode contains unique quad edges");
            overlay.Mode = 1;
            overlay.Wireframe = true;
            overlay.UpdateMeshes();
            overlay.Wireframe = false;
            values[0] = .2f;
            overlay.ValuesVersion++;
            overlay.UpdateMeshes();
            check(overlay.ColorUploads > colors, "native overlay field revision refreshes vertex colors");

            go.transform.localScale = Vector3.one;
            bone.localRotation = Quaternion.identity;
#if !KK
            bone.localPosition = Vector3.right * 3;
            overlay.Enabled = false;
            float movedBase = Read(camera, texture, pixel).g;
            overlay.Enabled = true;
            float movedOverlay = Read(camera, texture, pixel).g;
            check(Math.Abs(movedOverlay-movedBase) < .02f, "native draw follows bone movement without manual BakeMesh: " + movedBase + " -> " + movedOverlay);
            bone.localPosition = Vector3.zero;
            var oldRoot = source.rootBone;
            source.rootBone = go.transform;
            overlay.UpdateMeshes();
            check(overlay.NativeRenderer.rootBone == source.rootBone, "native renderer refreshes externally replaced root bone");
            source.rootBone = oldRoot;
            overlay.UpdateMeshes();
#endif
            var shown = new[] { (Vector3[])expected.vertices.Clone(), (Vector3[])expected.normals.Clone() };
            int revision = 1;
            bool active = true;
            MeshInterop.Register(source, poseOwner, "preview read-only fixture", () => new[] { bone }, null, null,
                () => revision, () => active, () => true, () => true, null, () => shown);
            registered = true;
            handle.DisplayNeeded = true;
            int inputBakes = handle.SamplerBakes, displayBakes = handle.DisplayBakes, skins = handle.SkinPreparations;
            int bvh = handle.InputBvhRefits, picks = handle.PickBvhRefits;
            int oldWireUploads = overlay.WireUploads;
            var input = (V3[])handle.Input.Positions.Clone();
            for (int i = 0; i < 6; i++)
            {
                shown[0][0] += Vector3.right * .001f;
                revision++;
                var preserved = (Vector3[])shown[0].Clone();
                handle.CaptureDisplayOnly(false);
                handle.RefreshPresentation();
                overlay.UpdateMeshes();
                check(!overlay.NativeActive && ReferenceEquals(handle.PreviewPositions, shown[0]) && Error(shown[0], preserved) == 0, "external overlay uses immutable published positions: " + i);
            }
            check(handle.SamplerBakes == inputBakes && handle.DisplayBakes == displayBakes && handle.SkinPreparations == skins && handle.InputBvhRefits == bvh && handle.PickBvhRefits == picks, "published preview performs no input/output bakes, inverse skinning or BVH refits");
            check(Error(MeshData.V(handle.Input.Positions), MeshData.V(input)) == 0 && overlay.WireUploads == oldWireUploads, "published preview leaves solver input and disabled wire untouched");
            handle.PickNeeded = true;
            handle.RefreshPresentation();
            check(handle.PreviewPositions == null && Error(MeshData.V(handle.DisplayPositions), shown[0]) < 1e-6f && handle.PickBvhRefits > picks, "entering author use materializes the current published snapshot and picking BVH");
            handle.PickNeeded = false;
            handle.RefreshPresentation();
            check(ReferenceEquals(handle.PreviewPositions, shown[0]), "exiting author use returns to read-only presentation without pose change");
            active = false;
            demand.Use(handle, false);
            overlay.UpdateMeshes();
            check(overlay.NativeActive == handle.NativePreview && handle.DisplayNeeded == !handle.NativePreview && !handle.PickNeeded, "provider disable restores host preview demand");
            demand.Clear();
        }
        finally
        {
            Camera.onPostRender -= draw;
            if (registered) MeshInterop.Unregister(source, poseOwner);
            overlay.Dispose();
            handle.Dispose();
            Object.DestroyImmediate(go);
            Object.DestroyImmediate(mesh);
            Object.DestroyImmediate(material);
            Object.DestroyImmediate(expected);
            Object.DestroyImmediate(actual);
            Object.DestroyImmediate(pixel);
            RenderTexture.active = oldActive;
        }
    }

    static BoneWeight Weight() { return new BoneWeight { boneIndex0 = 0, weight0 = 1 }; }
    static float Error(Vector3[] a, Vector3[] b)
    {
        if (a.Length != b.Length) return float.PositiveInfinity;
        float maximum = 0;
        for (int i = 0; i < a.Length; i++) maximum = Math.Max(maximum, (a[i] - b[i]).magnitude);
        return maximum;
    }
    static Color Read(Camera camera, RenderTexture texture, Texture2D pixel)
    {
        camera.Render();
        RenderTexture.active = texture;
        pixel.ReadPixels(new Rect(texture.width / 2, texture.height / 2, 1, 1), 0, 0);
        pixel.Apply();
        return pixel.GetPixel(0,0);
    }
}
