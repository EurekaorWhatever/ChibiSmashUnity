// Chibi Clash fighter sprite shader: URP 2D "Sprite-Unlit-Default" with filtered minification.
//
// Why (user report 2026-11-29: "I cannot see the face and the eyes while fighting", "movement is not very smooth"):
// the fighter sheets are 256 px cells shown ~100-180 px tall, and they have NO mipmaps (WebBuild crunch turns them off:
// mipmapped non-power-of-two sheets ship as RGBA32, >1 GB). Plain bilinear sampling then reads only 1 of every 2-3
// texels: the 1-3 px eye, eyebrow, nose and mouth strokes drop in and out from frame to frame, and edges shimmer while
// the fighter moves. This shader averages 4 bilinear taps spread over the screen pixel's footprint (ddx/ddy,
// alpha-weighted, so edges get no dark fringe) - what a mipmap would give, with no
// extra download and no change in resolution. At 1:1 or when magnified the result matches the default shader.
// Target: URP (untagged pass, like ChibiFxSpriteAdditive: draws with the 2D and the forward renderer), WebGL 2 and PC; budget 4 bilinear samples, fighters only (Art.FighterMat).
//
// Lives in Resources so player builds include it (Shader.Find from Art.FighterMat).
Shader "ChibiClash/SpriteSmooth"
{
    Properties
    {
        _MainTex ("Sprite Texture", 2D) = "white" {}
        [MaterialToggle] _ZWrite("ZWrite", Float) = 0

        [HideInInspector] _Color ("Tint", Color) = (1,1,1,1)
        [HideInInspector] PixelSnap ("Pixel snap", Float) = 0
        [HideInInspector] _RendererColor ("RendererColor", Color) = (1,1,1,1)
        [HideInInspector] _AlphaTex ("External Alpha", 2D) = "white" {}
        [HideInInspector] _EnableExternalAlpha ("Enable External Alpha", Float) = 0
    }

    SubShader
    {
        Tags {"Queue" = "Transparent" "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }

        Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
        Cull Off
        ZWrite [_ZWrite]

        Pass
        {
            HLSLPROGRAM
            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/Core2D.hlsl"

            #pragma vertex UnlitVertex
            #pragma fragment SmoothFragment

            struct Attributes
            {
                COMMON_2D_INPUTS
                half4 color : COLOR;
                UNITY_SKINNED_VERTEX_INPUTS
            };

            struct Varyings
            {
                COMMON_2D_OUTPUTS
                half4 color : COLOR;
            };

            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/2DCommon.hlsl"

            #pragma multi_compile_instancing
            #pragma multi_compile _ DEBUG_DISPLAY SKINNED_SPRITE

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
            CBUFFER_END

            Varyings UnlitVertex(Attributes input)
            {
                UNITY_SKINNED_VERTEX_COMPUTE(input);
                SetUpSpriteInstanceProperties();
                input.positionOS = UnityFlipSprite(input.positionOS, unity_SpriteProps.xy);

                Varyings o = CommonUnlitVertex(input);
                o.color = input.color * _Color * unity_SpriteColor;
                return o;
            }

            // Tap pattern: a 2x2 grid at +-1/4 of the screen pixel's footprint. Each tap is bilinear (4 texels), so the
            // four together average ~4x4 texels when the sprite is drawn at 1/2-1/3 size, as in fights. When the sprite is
            // at 1:1 or magnified the footprint is under one texel, the taps nearly coincide and the result equals a
            // single sample. Fixed count, no loop, no branch (shader-code.md); 4 samples on 2-4 fighter quads per frame.
            static const float TapSpread = 0.25;

            half4 Tap(float2 uv)
            {
                half4 s = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv, 0);
                return half4(s.rgb * s.a, s.a);   // premultiplied: no dark halo where the outline meets transparency
            }

            half4 SmoothFragment(Varyings input) : SV_Target
            {
                float2 uv = input.uv;
                float2 dx = ddx(uv) * TapSpread;   // derivatives taken once, outside any control flow
                float2 dy = ddy(uv) * TapSpread;
                half4 sum = Tap(uv - dx - dy) + Tap(uv + dx - dy) + Tap(uv - dx + dy) + Tap(uv + dx + dy);
                half alpha = sum.a * 0.25h;
                half3 rgb = sum.rgb / max(sum.a, 1e-4h);   // back to straight alpha for the sprite blend
                return half4(rgb, alpha) * input.color;
            }
            ENDHLSL
        }
    }
}
