Shader "Whalebone/CampEmbers"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Geometry+25" "RenderType"="Opaque" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            Cull Off
            ZWrite On
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Air;
            CBUFFER_END
            struct Attributes
            {
                float4 positionOS : POSITION;
                float4 tint : COLOR;
                float2 seed : TEXCOORD0;
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half3 tint : TEXCOORD0;
            };
            Varyings Vert(Attributes input)
            {
                Varyings output;
                float3 p = input.positionOS.xyz;
                float phase = _Air.x;
                float n = input.seed.x;
                float f = input.seed.y;
                if (f > 0)
                {
                    float wave = sin(phase*7 + n) + .51 * cos(phase*11 + n*2);
                    if (f > 1.5)
                    {
                        float u = frac(phase * .31830989 + n * .77);
                        p.xyz *= lerp(1,.08,u);
                        p.y += .15 + .88*u;
                        p.xz += .135*float2(sin(n),cos(n)) + .035*wave;
                        p.xz += _Air.yz*u*.04;
                    }
                    else
                    {
                        p.y *= 1 + .17*f*wave;
                        p.xz += f*f * (.018 * _Air.yz + .075 * float2(sin(n + 5*phase),cos(phase*3+n)));
                    }
                }
                output.positionCS = TransformObjectToHClip(p);
                output.tint = input.tint.rgb;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                return half4(input.tint,1);
            }
            ENDHLSL
        }
    }
}
