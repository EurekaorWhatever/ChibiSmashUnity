// UI colours on the web (UI/WebUiLayer.cs): the UI is drawn in sRGB values, like on Windows, into its own layer.
// Lives in Resources so the web build includes it.
Shader "ChibiClash/UiLayer"
{
    Properties { _MainTex ("Texture", 2D) = "white" {} }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Cull Off ZWrite Off ZTest Always

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
        ENDHLSL

        Pass // 0: the finished fight picture (linear) -> sRGB values, under the UI
        {
            Blend Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            half4 Frag(Varyings i) : SV_Target
            {
                return half4(LinearToSRGB(saturate(SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, i.texcoord).rgb)), 1);
            }
            ENDHLSL
        }

        Pass // 1: layer (sRGB values) -> screen, which encodes again: so decode first
        {
            Blend Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            TEXTURE2D(_MainTex);
            struct A { float4 p : POSITION; float2 uv : TEXCOORD0; };
            struct V { float4 p : SV_POSITION; float2 uv : TEXCOORD0; };
            V Vert(A a) { V o; o.p = float4(a.p.xy * 2.0 - 1.0, 0.0, 1.0); o.uv = a.uv; return o; }
            half4 Frag(V i) : SV_Target { return half4(SRGBToLinear(SAMPLE_TEXTURE2D(_MainTex, sampler_PointClamp, i.uv).rgb), 1); }
            ENDHLSL
        }

        Pass // 2: a picture inside the UI: its texture is decoded by the GPU, so back to sRGB values, times the tint
        {
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            float4 _Tint;
            struct A { float4 p : POSITION; float2 uv : TEXCOORD0; };
            struct V { float4 p : SV_POSITION; float2 uv : TEXCOORD0; };
            V Vert(A a) { V o; o.p = TransformObjectToHClip(a.p.xyz); o.uv = a.uv; return o; }
            half4 Frag(V i) : SV_Target
            {
                half4 t = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                return half4(LinearToSRGB(t.rgb) * _Tint.rgb, t.a * _Tint.a);
            }
            ENDHLSL
        }
    }
}
