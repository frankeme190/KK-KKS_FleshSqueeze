Shader "Hidden/FleshSqueeze/WeightOverlay"
{
    Properties
    {
        _MainTex ("Weight ramp", 2D) = "white" {}
        _BinaryMask ("Projection participation", Float) = 0
        _ZTest ("Depth test", Float) = 4
        _AuthorThrough ("Ignore non-author occluders", Float) = 0
        _AuthorHidden ("Hidden author selection", Float) = 0
        _AuthorDepth ("Author surface depth", 2D) = "white" {}
        _Color ("Overlay tint", Color) = (1,1,1,1)
        _Solid ("Solid author surface", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        CGINCLUDE
        #include "UnityCG.cginc"
        sampler2D _AuthorDepth;
        float4x4 _AuthorWorldToClip, _AuthorWorldToView;
        float _AuthorThrough, _AuthorHidden;
        float4 AuthorPosition(float4 vertex)
        {
            return mul(_AuthorWorldToClip, mul(unity_ObjectToWorld, vertex));
        }
        float AuthorEye(float4 vertex)
        {
            return -mul(_AuthorWorldToView, mul(unity_ObjectToWorld, vertex)).z;
        }
        void AuthorVisibility(float4 position, float eye)
        {
            if (_AuthorThrough < .5) return;
            float2 uv = position.xy / position.w * .5 + .5;
            #if UNITY_UV_STARTS_AT_TOP
            uv.y = 1 - uv.y;
            #endif
            float front = tex2D(_AuthorDepth, uv).r;
            float visible = front + max(.0002, abs(eye) * .00002) - eye;
            clip(_AuthorHidden > .5 ? -visible : visible);
        }
        ENDCG
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest [_ZTest]
            Cull Off
            Offset -1, -1
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            float _BinaryMask;
            struct Input { float4 vertex : POSITION; float4 color : COLOR; };
            struct Output { float4 position : SV_POSITION; float2 weightAlpha : TEXCOORD0; float4 author : TEXCOORD1; float eye : TEXCOORD2; };
            Output vert(Input input)
            {
                Output output;
                output.position = UnityObjectToClipPos(input.vertex);
                output.weightAlpha = input.color.ra;
                output.author = AuthorPosition(input.vertex);
                output.eye = AuthorEye(input.vertex);
                return output;
            }
            fixed4 frag(Output input) : SV_Target
            {
                AuthorVisibility(input.author, input.eye);
                // Interpolate the scalar first, then map it. Interpolating endpoint
                // RGB would skip the rainbow on coarse blue-to-red triangles.
                float weight = _BinaryMask > .5 ? step(.5, input.weightAlpha.x) : saturate(input.weightAlpha.x);
                float u = weight * (1 - _MainTex_TexelSize.x) + .5 * _MainTex_TexelSize.x;
                fixed4 color = tex2D(_MainTex, float2(u, .5));
                color.a = saturate(input.weightAlpha.y);
                return color;
            }
            ENDCG
        }
        Pass
        {
            ZWrite On
            ZTest LEqual
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            struct Output { float4 position : SV_POSITION; float eye : TEXCOORD0; };
            Output vert(float4 vertex : POSITION)
            {
                Output output;
                output.position = AuthorPosition(vertex);
                output.eye = AuthorEye(vertex);
                return output;
            }
            float4 frag(Output input) : SV_Target { return input.eye.xxxx; }
            ENDCG
        }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest [_ZTest]
            Cull Off
            Offset -1, -1
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 _Color;
            float _Solid;
            struct Input { float4 vertex : POSITION; float4 color : COLOR; };
            struct Output { float4 position : SV_POSITION; float4 color : COLOR; float4 author : TEXCOORD0; float eye : TEXCOORD1; };
            Output vert(Input input)
            {
                Output output;
                output.position = UnityObjectToClipPos(input.vertex);
                output.color = (_Solid > .5 ? float4(1,1,1,1) : input.color) * _Color;
                output.author = AuthorPosition(input.vertex);
                output.eye = AuthorEye(input.vertex);
                return output;
            }
            fixed4 frag(Output input) : SV_Target
            {
                AuthorVisibility(input.author, input.eye);
                return input.color;
            }
            ENDCG
        }
    }
}
