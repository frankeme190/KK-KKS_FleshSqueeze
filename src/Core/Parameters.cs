using System;
using System.Runtime.Serialization;

namespace FleshSqueeze.Core
{
    [DataContract]
    public sealed class Parameters
    {
        [DataMember(Order = 0)]
        public float Strength = 1;
        [DataMember(Order = 1)]
        public float Depth = .002f;
        [DataMember(Order = 2)]
        public float Transition = .003f;
        [DataMember(Order = 3)]
        public float Bulge = .001f;
        [DataMember(Order = 4)]
        public float Width = .01f;
        [DataMember(Order = 5)]
        public float Projection = .02f;
        [DataMember(Order = 6)]
        public float Smoothing = .5f;
        [DataMember(Order = 7)]
        public int Iterations = 6;
        [DataMember(Order = 8)]
        public bool Polynomial = true;
        [DataMember(Order = 9)]
        public float Exponent = 12;
        [DataMember(Order = 10)]
        public bool Pressure;
        [DataMember(Order = 11)]
        public bool Protection;
        [DataMember(Order = 12)]
        public bool InvertProtection;
        [DataMember(Order = 13)]
        public float OuterFeather = .003f;
        [DataMember(Order = 14)]
        public bool PressureProjection;
        public Parameters Copy()
        {
            return (Parameters)MemberwiseClone();
        }

        public void Validate()
        {
            float[] values =
            {
                Strength,
                Depth,
                Transition,
                Bulge,
                Width,
                Projection,
                Smoothing,
                Exponent,
                OuterFeather
            };
            foreach (float value in values)
                if (!Numbers.Finite(value))
                    throw new InvalidOperationException("Non-finite parameter");
            Strength = Numbers.Clamp(Strength, 0, 10);
            Depth = Numbers.Clamp(Depth, 0, 1000);
            Bulge = Numbers.Clamp(Bulge, 0, 1000);
            Transition = Numbers.Clamp(Transition, 0, 1000);
            Width = Numbers.Clamp(Width, 0, 1000);
            Projection = Numbers.Clamp(Projection, 1e-6f, 1);
            Smoothing = Numbers.Unit(Smoothing);
            Iterations = Math.Max(0, Math.Min(20, Iterations));
            Exponent = Numbers.Clamp(Exponent, 1.1f, 24);
            OuterFeather = Numbers.Clamp(OuterFeather, 0, 1);
        }

        public float DistanceRange
        {
            get
            {
                return Math.Max(Transition, 1e-6f) + Math.Max(Width, 1e-6f) + OuterFeather;
            }
        }

        public float FeatherStart
        {
            get
            {
                float r = Math.Max(Transition, 1e-6f), w = Math.Max(Width, 1e-6f);
                if (!Polynomial)
                    return r + w * .5f;
                double n = Numbers.Clamp(Exponent, 1.1f, 24);
                return (float)((r + w) * (1 - Math.Pow(1 / (2 * n), 1 / (n - 1))));
            }
        }

        // Stretch only the descending outer lobe. This remap has unit derivative
        // at the peak; the quintic weight has zero first/second derivatives there
        // and at the new edge. The default zero path is the exact original curve.
        public float FeatherDistance(float distance, out float weight)
        {
            weight = 1;
            if (OuterFeather <= 0)
                return distance;
            float r = Math.Max(Transition, 1e-6f), w = Math.Max(Width, 1e-6f), start = FeatherStart;
            if (distance <= start)
                return distance;
            if (distance >= r + w + OuterFeather)
            {
                weight = 0;
                return r + w;
            }

            float span = Math.Max(r + w - start, 1e-12f), extended = span + OuterFeather, x = distance - start;
            weight = Numbers.Smoother(1 - x / extended);
            return start + x / (1 + (1 / span - 1 / extended) * x);
        }

        public float Curve(float distance)
        {
            float feather;
            distance = FeatherDistance(distance, out feather);
            float r = Math.Max(Transition, 1e-6f), w = Math.Max(Width, 1e-6f);
            if (distance >= r + w || Strength <= 0)
                return 0;
            if (Polynomial)
            {
                double n = Numbers.Clamp(Exponent, 1.1f, 24), x = Numbers.Unit(1 - distance / (r + w));
                double f = x - 2 * Math.Pow(x, n), peak = Math.Pow(1 / (2 * n), 1 / (n - 1)) * (1 - 1 / n);
                return (float)((Depth * Math.Min(f, 0) + Bulge * Math.Max(f, 0) / peak) * Strength) * feather;
            }

            float t = Numbers.Unit((distance - r) / w);
            return (-Depth * (1 - Numbers.Smoother(distance / r)) + Bulge * 16 * t * t * (1 - t) * (1 - t)) * Strength * feather;
        }

        public float Range(float distance)
        {
            float r = Math.Max(Transition, 1e-6f), w = Math.Max(Width, 1e-6f);
            if (OuterFeather > 0)
                return Strength > 0 && distance < r + w + OuterFeather ? Numbers.Smoother(1 - (distance - r) / (w + OuterFeather)) : 0;
            return Strength > 0 && distance < r + w ? 1 - Numbers.Smoother((distance - r) / w) : 0;
        }
    }
}
