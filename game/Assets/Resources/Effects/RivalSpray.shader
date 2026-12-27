Shader "Whalebone/RivalSpray"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull Back
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

            struct Interpolators
            {
                float4 pos : SV_POSITION;
                half4 tint : COLOR;
                float fog : TEXCOORD0;
                float2 soft : TEXCOORD1;
            };
            Interpolators Vert(float4 p : POSITION, half4 tint : COLOR, float2 radius : TEXCOORD0)
            {
                Interpolators o;
                float3 pointVS=TransformWorldToView(TransformObjectToWorld(p.xyz));
                pointVS.xy+=radius;
                o.pos=mul(UNITY_MATRIX_P,float4(pointVS,1));
                o.soft=sign(radius);
                o.tint=tint;
                o.fog=ComputeFogFactor(o.pos.z);
                return o;
            }
            half4 Frag(Interpolators i) : SV_Target
            {
                float3 lit=i.tint.rgb;
                #if defined(UNITY_COLORSPACE_GAMMA)
                    lit=LinearToSRGB(max(0,lit));
                #endif
                // 烟尘和闪光的柔边随团块膨胀。水珠与木屑是有体积的独立棱面。
                float2 p=i.soft;
                float cloud=1+.105*sin(p.x*8+p.y*3)*sin(p.y*11+p.x*4);
                float opacity=saturate(1-dot(p,p)*cloud);
                opacity=opacity*opacity*(3-2*opacity);
                return half4(MixFog(lit,i.fog),i.tint.a*opacity);
            }
            ENDHLSL
        }
    }
}
