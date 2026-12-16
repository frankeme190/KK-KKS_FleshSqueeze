using System;

namespace UnityEngine
{
    internal static class Time
    {
        public static int captureFramerate;
    }

    internal struct Vector4
    {
        public float x, y, z, w;
        public Vector4(float x, float y, float z, float w) { this.x=x; this.y=y; this.z=z; this.w=w; }
        public static Vector4 zero { get { return new Vector4(0f, 0f, 0f, 0f); } }
        public static Vector4 operator +(Vector4 a, Vector4 b) { return new Vector4(a.x+b.x, a.y+b.y, a.z+b.z, a.w+b.w); }
        public static Vector4 operator *(Vector4 a, float b) { return new Vector4(a.x*b, a.y*b, a.z*b, a.w*b); }
    }

    internal struct BoneWeight
    {
        public int boneIndex0, boneIndex1, boneIndex2, boneIndex3;
        public float weight0, weight1, weight2, weight3;
    }

    internal struct Vector3
    {
        public float x;
        public float y;
        public float z;

        public Vector3(float x, float y, float z)
        {
            this.x = x;
            this.y = y;
            this.z = z;
        }

        public static Vector3 zero { get { return new Vector3(0f, 0f, 0f); } }
        public static Vector3 one { get { return new Vector3(1f, 1f, 1f); } }
        public static Vector3 up { get { return new Vector3(0f, 1f, 0f); } }
        public static Vector3 down { get { return new Vector3(0f, -1f, 0f); } }
        public static Vector3 left { get { return new Vector3(-1f, 0f, 0f); } }
        public static Vector3 right { get { return new Vector3(1f, 0f, 0f); } }
        public static Vector3 back { get { return new Vector3(0f, 0f, -1f); } }
        public static Vector3 forward { get { return new Vector3(0f, 0f, 1f); } }
        public float sqrMagnitude { get { return x * x + y * y + z * z; } }
        public float magnitude { get { return (float)Math.Sqrt(sqrMagnitude); } }
        public Vector3 normalized { get { float m = magnitude; return m > 0.000001f ? this / m : zero; } }
        public void Normalize() { float m = magnitude; if (m > 0.000001f) { x/=m; y/=m; z/=m; } }

        public static Vector3 Lerp(Vector3 a, Vector3 b, float t)
        {
            t = Mathf.Clamp01(t);
            return a + (b - a) * t;
        }

        public static float Dot(Vector3 a, Vector3 b) { return a.x * b.x + a.y * b.y + a.z * b.z; }
        public static Vector3 Cross(Vector3 a, Vector3 b)
        {
            return new Vector3(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
        }
        public static float Distance(Vector3 a, Vector3 b) { return (a - b).magnitude; }
        public static Vector3 operator +(Vector3 a, Vector3 b) { return new Vector3(a.x + b.x, a.y + b.y, a.z + b.z); }
        public static Vector3 operator -(Vector3 a, Vector3 b) { return new Vector3(a.x - b.x, a.y - b.y, a.z - b.z); }
        public static Vector3 operator -(Vector3 a) { return new Vector3(-a.x, -a.y, -a.z); }
        public static Vector3 operator *(Vector3 a, float b) { return new Vector3(a.x * b, a.y * b, a.z * b); }
        public static Vector3 operator *(float b, Vector3 a) { return a * b; }
        public static Vector3 operator /(Vector3 a, float b) { return new Vector3(a.x / b, a.y / b, a.z / b); }
        public override string ToString() { return "(" + x + ", " + y + ", " + z + ")"; }
    }

    internal struct Quaternion
    {
        public float x;
        public float y;
        public float z;
        public float w;

        public Quaternion(float x, float y, float z, float w)
        {
            this.x = x; this.y = y; this.z = z; this.w = w;
        }

        public static Quaternion identity { get { return new Quaternion(0f, 0f, 0f, 1f); } }

        public static Quaternion FromToRotation(Vector3 from, Vector3 to)
        {
            from = from.normalized;
            to = to.normalized;
            float dot = Mathf.Clamp(Vector3.Dot(from, to), -1f, 1f);
            if (dot > 0.999999f)
                return identity;
            if (dot < -0.999999f)
            {
                Vector3 axis = Vector3.Cross(from, Vector3.right);
                if (axis.sqrMagnitude < 0.000001f)
                    axis = Vector3.Cross(from, Vector3.up);
                axis = axis.normalized;
                return new Quaternion(axis.x, axis.y, axis.z, 0f);
            }
            Vector3 cross = Vector3.Cross(from, to);
            Quaternion result = new Quaternion(cross.x, cross.y, cross.z, 1f + dot);
            return result.normalized;
        }

        public static Quaternion LookRotation(Vector3 forward, Vector3 up)
        {
            forward = forward.normalized;
            Vector3 right = Vector3.Cross(up, forward).normalized;
            up = Vector3.Cross(forward, right);
            float m00=right.x, m01=up.x, m02=forward.x;
            float m10=right.y, m11=up.y, m12=forward.y;
            float m20=right.z, m21=up.z, m22=forward.z;
            float trace = m00 + m11 + m22;
            Quaternion q;
            if (trace > 0f)
            {
                float s = (float)Math.Sqrt(trace + 1f) * 2f;
                q = new Quaternion((m21-m12)/s, (m02-m20)/s, (m10-m01)/s, 0.25f*s);
            }
            else if (m00 > m11 && m00 > m22)
            {
                float s = (float)Math.Sqrt(1f+m00-m11-m22)*2f;
                q = new Quaternion(0.25f*s, (m01+m10)/s, (m02+m20)/s, (m21-m12)/s);
            }
            else if (m11 > m22)
            {
                float s = (float)Math.Sqrt(1f+m11-m00-m22)*2f;
                q = new Quaternion((m01+m10)/s, 0.25f*s, (m12+m21)/s, (m02-m20)/s);
            }
            else
            {
                float s = (float)Math.Sqrt(1f+m22-m00-m11)*2f;
                q = new Quaternion((m02+m20)/s, (m12+m21)/s, 0.25f*s, (m10-m01)/s);
            }
            return q.normalized;
        }

        public static float Angle(Quaternion a, Quaternion b)
        {
            float dot = Math.Abs(a.x*b.x+a.y*b.y+a.z*b.z+a.w*b.w);
            return (float)(Math.Acos(Math.Min(1.0, dot)) * 2.0 * 180.0 / Math.PI);
        }

        public Quaternion normalized
        {
            get
            {
                float length = (float)Math.Sqrt(x*x + y*y + z*z + w*w);
                return length > 0.000001f ? new Quaternion(x/length, y/length, z/length, w/length) : identity;
            }
        }

        public static Quaternion Slerp(Quaternion a, Quaternion b, float t)
        {
            t = Mathf.Clamp01(t);
            float dot = a.x*b.x + a.y*b.y + a.z*b.z + a.w*b.w;
            if (dot < 0f)
            {
                b = new Quaternion(-b.x, -b.y, -b.z, -b.w);
                dot = -dot;
            }
            if (dot > 0.9995f)
                return new Quaternion(a.x+(b.x-a.x)*t, a.y+(b.y-a.y)*t, a.z+(b.z-a.z)*t, a.w+(b.w-a.w)*t).normalized;
            float theta = (float)Math.Acos(Mathf.Clamp(dot, -1f, 1f));
            float sine = (float)Math.Sin(theta);
            float left = (float)Math.Sin((1f-t)*theta) / sine;
            float right = (float)Math.Sin(t*theta) / sine;
            return new Quaternion(a.x*left+b.x*right, a.y*left+b.y*right, a.z*left+b.z*right, a.w*left+b.w*right);
        }

        public static Quaternion Inverse(Quaternion value)
        {
            float lengthSquared = value.x*value.x + value.y*value.y + value.z*value.z + value.w*value.w;
            return lengthSquared > 0.000001f
                ? new Quaternion(-value.x/lengthSquared, -value.y/lengthSquared, -value.z/lengthSquared, value.w/lengthSquared)
                : identity;
        }

        public static Quaternion operator *(Quaternion a, Quaternion b)
        {
            return new Quaternion(
                a.w*b.x + a.x*b.w + a.y*b.z - a.z*b.y,
                a.w*b.y - a.x*b.z + a.y*b.w + a.z*b.x,
                a.w*b.z + a.x*b.y - a.y*b.x + a.z*b.w,
                a.w*b.w - a.x*b.x - a.y*b.y - a.z*b.z);
        }

        public static Vector3 operator *(Quaternion rotation, Vector3 point)
        {
            Vector3 q = new Vector3(rotation.x, rotation.y, rotation.z);
            Vector3 uv = Vector3.Cross(q, point);
            Vector3 uuv = Vector3.Cross(q, uv);
            return point + (uv * rotation.w + uuv) * 2f;
        }
    }

    internal struct Matrix4x4
    {
        public static int InverseCalls;
        private float[] _m;

        public float this[int row, int column]
        {
            get { return _m == null ? 0f : _m[row*4+column]; }
            set { if (_m == null) _m = new float[16]; _m[row*4+column] = value; }
        }

        public static Matrix4x4 identity
        {
            get
            {
                Matrix4x4 m = new Matrix4x4();
                m[0,0]=m[1,1]=m[2,2]=m[3,3]=1f;
                return m;
            }
        }

        public Vector4 GetColumn(int column)
        {
            return new Vector4(this[0,column], this[1,column], this[2,column], this[3,column]);
        }

        public float determinant
        {
            get
            {
                float a=this[0,0], b=this[0,1], c=this[0,2];
                float d=this[1,0], e=this[1,1], f=this[1,2];
                float g=this[2,0], h=this[2,1], i=this[2,2];
                return a*(e*i-f*h)-b*(d*i-f*g)+c*(d*h-e*g);
            }
        }

        public Matrix4x4 transpose
        {
            get
            {
                Matrix4x4 result = new Matrix4x4();
                for (int r=0;r<4;r++) for (int c=0;c<4;c++) result[r,c]=this[c,r];
                return result;
            }
        }

        public Matrix4x4 inverse
        {
            get
            {
                InverseCalls++;
                double[,] a = new double[4,8];
                for (int r=0;r<4;r++) for (int c=0;c<4;c++) { a[r,c]=this[r,c]; a[r,c+4]=r==c?1.0:0.0; }
                for (int pivot=0;pivot<4;pivot++)
                {
                    int best=pivot;
                    for (int r=pivot+1;r<4;r++) if (Math.Abs(a[r,pivot])>Math.Abs(a[best,pivot])) best=r;
                    if (Math.Abs(a[best,pivot])<1e-12) return identity;
                    if (best!=pivot) for (int c=0;c<8;c++) { double t=a[pivot,c]; a[pivot,c]=a[best,c]; a[best,c]=t; }
                    double divisor=a[pivot,pivot];
                    for (int c=0;c<8;c++) a[pivot,c]/=divisor;
                    for (int r=0;r<4;r++) if (r!=pivot)
                    {
                        double factor=a[r,pivot];
                        for (int c=0;c<8;c++) a[r,c]-=factor*a[pivot,c];
                    }
                }
                Matrix4x4 result=new Matrix4x4();
                for (int r=0;r<4;r++) for (int c=0;c<4;c++) result[r,c]=(float)a[r,c+4];
                return result;
            }
        }

        public static Matrix4x4 TRS(Vector3 position, Quaternion q, Vector3 scale)
        {
            q=q.normalized;
            float xx=q.x*q.x, yy=q.y*q.y, zz=q.z*q.z;
            float xy=q.x*q.y, xz=q.x*q.z, yz=q.y*q.z;
            float wx=q.w*q.x, wy=q.w*q.y, wz=q.w*q.z;
            Matrix4x4 m=identity;
            m[0,0]=(1f-2f*(yy+zz))*scale.x; m[1,0]=2f*(xy+wz)*scale.x; m[2,0]=2f*(xz-wy)*scale.x;
            m[0,1]=2f*(xy-wz)*scale.y; m[1,1]=(1f-2f*(xx+zz))*scale.y; m[2,1]=2f*(yz+wx)*scale.y;
            m[0,2]=2f*(xz+wy)*scale.z; m[1,2]=2f*(yz-wx)*scale.z; m[2,2]=(1f-2f*(xx+yy))*scale.z;
            m[0,3]=position.x; m[1,3]=position.y; m[2,3]=position.z;
            return m;
        }

        public Vector3 MultiplyPoint3x4(Vector3 point)
        {
            return new Vector3(
                this[0,0]*point.x+this[0,1]*point.y+this[0,2]*point.z+this[0,3],
                this[1,0]*point.x+this[1,1]*point.y+this[1,2]*point.z+this[1,3],
                this[2,0]*point.x+this[2,1]*point.y+this[2,2]*point.z+this[2,3]);
        }

        public Vector3 MultiplyVector(Vector3 value)
        {
            return new Vector3(
                this[0,0]*value.x+this[0,1]*value.y+this[0,2]*value.z,
                this[1,0]*value.x+this[1,1]*value.y+this[1,2]*value.z,
                this[2,0]*value.x+this[2,1]*value.y+this[2,2]*value.z);
        }

        public static Matrix4x4 operator *(Matrix4x4 a, Matrix4x4 b)
        {
            Matrix4x4 result=new Matrix4x4();
            for (int r=0;r<4;r++) for (int c=0;c<4;c++)
            {
                float value=0f;
                for (int k=0;k<4;k++) value+=a[r,k]*b[k,c];
                result[r,c]=value;
            }
            return result;
        }
    }

    internal sealed class Transform
    {
        private readonly System.Collections.Generic.List<Transform> _children = new System.Collections.Generic.List<Transform>();
        public string name;
        public GameObject gameObject;
        public Transform parent { get; private set; }
        public Vector3 localPosition = Vector3.zero;
        public Quaternion localRotation = Quaternion.identity;
        public Vector3 localScale = Vector3.one;
        public int childCount { get { return _children.Count; } }
        public Matrix4x4 localToWorldMatrix { get { Matrix4x4 local=Matrix4x4.TRS(localPosition,localRotation,localScale); return parent!=null?parent.localToWorldMatrix*local:local; } }
        public Matrix4x4 worldToLocalMatrix { get { return localToWorldMatrix.inverse; } }
        public Vector3 position { get { return localToWorldMatrix.MultiplyPoint3x4(Vector3.zero); } }
        public Quaternion rotation { get { return KksJigglePhysics.JiggleMatrixUtil.Rotation(localToWorldMatrix); } }
        public Vector3 lossyScale { get { return KksJigglePhysics.JiggleMatrixUtil.Scale(localToWorldMatrix); } }
        public Transform(string name) { this.name=name; }
        public Transform GetChild(int index) { return _children[index]; }
        public T GetComponent<T>() where T : class { return null; }
        public void SetParent(Transform value, bool worldPositionStays)
        {
            if (parent!=null) parent._children.Remove(this);
            parent=value;
            if (parent!=null) parent._children.Add(this);
        }
    }

    internal static class Mathf
    {
        public const float Epsilon = float.Epsilon;
        public static float Sqrt(float value) { return (float)Math.Sqrt(value); }
        public static float Clamp01(float value) { return Clamp(value, 0f, 1f); }
        public static float Clamp(float value, float min, float max) { return value < min ? min : value > max ? max : value; }
        public static int Clamp(int value, int min, int max) { return value < min ? min : value > max ? max : value; }
        public static float Max(float a, float b) { return a > b ? a : b; }
        public static int Max(int a, int b) { return a > b ? a : b; }
        public static float Min(float a, float b) { return a < b ? a : b; }
        public static int Min(int a, int b) { return a < b ? a : b; }
        public static float Lerp(float a, float b, float t) { return a + (b-a)*Clamp01(t); }
        public static float Abs(float value) { return Math.Abs(value); }
        public static int RoundToInt(float value) { return (int)Math.Round(value, MidpointRounding.ToEven); }
        public static int FloorToInt(float value) { return (int)Math.Floor(value); }
        public static bool Approximately(float a, float b) { return Math.Abs(a-b) < 0.000001f; }
        public static float Pow(float value, float power) { return (float)Math.Pow(value, power); }
    }
}

namespace KksJigglePhysics
{
    internal sealed class JiggleProxyMarker { }
}
