using System.Collections.Generic;
using UnityEngine;

namespace KksJigglePhysics
{
    internal static class JiggleLegacyRenderer
    {
        public static void GetSharedMaterials(this Renderer renderer, List<Material> destination)
        {
            // Unity 5.6 only exposes the array getter. Keep the caller's list/cache intact.
            destination.Clear();
            destination.AddRange(renderer.sharedMaterials);
        }
    }
}
