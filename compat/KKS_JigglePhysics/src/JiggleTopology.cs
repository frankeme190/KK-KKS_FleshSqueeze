using System.Collections.Generic;
using UnityEngine;

namespace KksJigglePhysics
{
    internal sealed class JiggleTopologyNode
    {
        public bool Enabled;
        public Vector3 Head;
        public int[] Children = new int[0];
    }

    internal static class JiggleTopology
    {
        private const float MergeThreshold = 0.01f;

        public static JiggleBoneMode[] Classify(IList<JiggleTopologyNode> nodes, IList<int> roots)
        {
            JiggleBoneMode[] modes = new JiggleBoneMode[nodes != null ? nodes.Count : 0];
            if (nodes == null || roots == null)
                return modes;
            for (int i = 0; i < roots.Count; i++)
                Visit(nodes, roots[i], -1, new List<int>(), modes);
            return modes;
        }

        private static int Visit(
            IList<JiggleTopologyNode> nodes,
            int index,
            int lastJiggleParent,
            List<int> promotionQueue,
            JiggleBoneMode[] modes)
        {
            JiggleTopologyNode node = nodes[index];
            int jiggleCount = 0;
            if (lastJiggleParent < 0 && node.Enabled)
            {
                lastJiggleParent = index;
                modes[index] = JiggleBoneMode.Root;
            }
            else if (node.Enabled)
            {
                int lastBone = index;
                for (int i = 0; i < promotionQueue.Count; i++)
                {
                    int promoted = promotionQueue[i];
                    bool merged = (nodes[promoted].Head - nodes[lastBone].Head).magnitude < MergeThreshold;
                    if (!merged)
                    {
                        int parent = FindParent(nodes, promoted);
                        if (parent >= 0)
                            merged = (nodes[promoted].Head - nodes[parent].Head).magnitude < MergeThreshold;
                    }
                    modes[promoted] = merged ? JiggleBoneMode.Merge : JiggleBoneMode.Normal;
                    lastBone = promoted;
                }
                promotionQueue.Clear();
                modes[index] = node.Children.Length > 0 ? JiggleBoneMode.Normal : JiggleBoneMode.Tip;
                lastJiggleParent = index;
                jiggleCount++;
            }
            else if (lastJiggleParent >= 0)
            {
                promotionQueue.Add(index);
            }

            if (node.Children.Length == 0)
                promotionQueue.Clear();
            for (int i = 0; i < node.Children.Length; i++)
                jiggleCount += Visit(nodes, node.Children[i], lastJiggleParent, new List<int>(promotionQueue), modes);
            if (jiggleCount == 0)
            {
                if (modes[index] == JiggleBoneMode.Root)
                    modes[index] = JiggleBoneMode.Solo;
                else if (modes[index] == JiggleBoneMode.Normal)
                    modes[index] = JiggleBoneMode.Tip;
            }
            return jiggleCount;
        }

        private static int FindParent(IList<JiggleTopologyNode> nodes, int child)
        {
            for (int i = 0; i < nodes.Count; i++)
            {
                int[] children = nodes[i].Children;
                for (int j = 0; j < children.Length; j++)
                    if (children[j] == child)
                        return i;
            }
            return -1;
        }
    }
}
