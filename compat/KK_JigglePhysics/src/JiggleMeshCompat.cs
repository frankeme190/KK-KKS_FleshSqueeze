using System;

namespace KksJigglePhysics
{
    internal static class JiggleMeshCompat
    {
        public const int MaximumVertices = 65535;

        public static void RequireVertices(int count, int requestedBudget)
        {
            int budget = Math.Min(MaximumVertices, requestedBudget);
            if (count > budget)
                throw new InvalidOperationException("KK / Unity 5.6 单网格最多 65535 顶点；本次处理超过有效预算 "
                    + budget + "。已取消候选，原网格保留；请降低细分级数。存档中的原预算仍保留。");
        }
    }
}
