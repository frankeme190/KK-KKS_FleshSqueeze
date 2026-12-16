using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace FleshSqueeze.Core
{
    // JSON serializers erase IEEE negative zero. Keep only its sparse component
    // indices; mesh output signatures still verify the complete native bits.
    static class SignedZeroVectors
    {
        [StructLayout(LayoutKind.Explicit)]
        struct FloatBits
        {
            [FieldOffset(0)]
            public float Value;
            [FieldOffset(0)]
            public int Bits;
        }

        public static DocumentState Prepare(DocumentState source)
        {
            var document = DocumentSnapshot.ShallowCopy(source);
            for (int i = 0; i < document.Targets.Count; i++)
            {
                var target = document.Targets[i];
                if (target.Operations.Count == 0)
                    continue;
                target = DocumentCopy.RecordHeader(target);
                target.Operations = new List<MeshOperation>(target.Operations);
                document.Targets[i] = target;
                for (int j = 0; j < target.Operations.Count; j++)
                {
                    var operation = DocumentCopy.RecordHeader(target.Operations[j]);
                    operation.DeltaNegativeZeros = Capture(operation.Delta);
                    operation.NormalNegativeZeros = Capture(operation.DeltaNormals);
                    operation.TangentNegativeZeros = Capture(operation.DeltaTangents);
                    target.Operations[j] = operation;
                }
            }

            for (int i = 0; i < document.SourceBakes.Count; i++)
            {
                var bake = DocumentCopy.RecordHeader(document.SourceBakes[i]);
                bake.DeltaNegativeZeros = Capture(bake.Delta);
                document.SourceBakes[i] = bake;
            }

            return document;
        }

        public static void Restore(DocumentState document)
        {
            if (document.Targets != null)
                foreach (var target in document.Targets)
                    if (target != null && target.Operations != null)
                        foreach (var operation in target.Operations)
                            if (operation != null)
                            {
                                Restore(operation.Delta, operation.DeltaNegativeZeros);
                                Restore(operation.DeltaNormals, operation.NormalNegativeZeros);
                                Restore(operation.DeltaTangents, operation.TangentNegativeZeros);
                            }

            if (document.SourceBakes != null)
                foreach (var bake in document.SourceBakes)
                    if (bake != null)
                        Restore(bake.Delta, bake.DeltaNegativeZeros);
        }

        static int[] Capture(V3[] values)
        {
            if (values == null)
                return null;
            List<int> indices = null;
            for (int i = 0; i < values.Length; i++)
                for (int component = 0; component < 3; component++)
                    if (new FloatBits
                    {
                        Value = Component(values[i], component)
                    }.Bits == int.MinValue)
                    {
                        if (indices == null)
                            indices = new List<int>();
                        indices.Add(checked(i * 3 + component));
                    }

            return indices == null ? null : indices.ToArray();
        }

        static void Restore(V3[] values, int[] indices)
        {
            if (indices == null)
                return;
            if (values == null)
                throw new InvalidOperationException("Negative-zero metadata has no vector array");
            int previous = -1;
            float negativeZero = new FloatBits
            {
                Bits = int.MinValue
            }.Value;
            foreach (int index in indices)
            {
                if (index <= previous || index < 0 || (long)index >= (long)values.Length * 3)
                    throw new InvalidOperationException("Invalid negative-zero component index");
                previous = index;
                int vertex = index / 3, component = index % 3;
                var value = values[vertex];
                if (Component(value, component) != 0)
                    throw new InvalidOperationException("Negative-zero metadata marks a nonzero component");
                if (component == 0)
                    value.X = negativeZero;
                else if (component == 1)
                    value.Y = negativeZero;
                else
                    value.Z = negativeZero;
                values[vertex] = value;
            }
        }

        static float Component(V3 value, int component)
        {
            return component == 0 ? value.X : component == 1 ? value.Y : value.Z;
        }
    }
}
