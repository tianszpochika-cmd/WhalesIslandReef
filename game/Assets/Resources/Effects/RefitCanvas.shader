Shader "Whalebone/RefitCanvas"
{
    Properties
    {
        [HideInInspector] _DriftWeather ("Phase, wind, light and rain", Vector) = (0,0,1,0)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent-80" }
        Pass
        {
            Name "Reinforcement"
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull Back
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha
            Offset -1, -1
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _DriftWeather;
            CBUFFER_END
            struct Varyings
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 normal : TEXCOORD1;
                float fog : TEXCOORD2;
            };
            Varyings Vert(float4 pos : POSITION, float3 normal : NORMAL, float2 uv : TEXCOORD0)
            {
                Varyings o;
                o.pos = TransformObjectToHClip(pos.xyz);
                o.normal = TransformObjectToWorldNormal(normal);
                o.uv = uv * 4;
                o.fog = ComputeFogFactor(o.pos.z);
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                // 保留原单桅船 4×4 图集中的撑杆和索具。只给原帆边、帆面与帆脚增加包布。
                float band=floor(i.uv.y)*4 + floor(i.uv.x);
                clip(1.25-abs(band-8));
                float2 p=frac(i.uv);
                float dy=max(.001,fwidth(i.uv.y));
                float dx=max(.001,fwidth(i.uv.x));
                float weave=(1-smoothstep(.008,.018,max(dx,dy)))*sin(348*p.x)*cos(303*p.y);
                half3 ink;
                float alpha;
                if (band<7.5)
                {
                    // 替换原红色帆边，绿漆包边两侧留黄麻压线。
                    float cord=1-smoothstep(.052,.052+dy,min(abs(p.y-.2),abs(p.y-.8)));
                    float pins=step(.44,frac(p.x*58))*(1-smoothstep(.007,.023,dx));
                    ink=lerp(half3(.018,.18,.175),half3(.84,.505,.135),cord*(.86+pins*.14));
                    alpha=.99;
                }
                else if (band<8.5)
                {
                    // 每块裁片的上缘叠新帆布，下缘缝成双线。经纬纹随近景逐渐显露。
                    float seamDist=abs(p.y-.16);
                    float strip=1-smoothstep(.07,.07+dy,seamDist);
                    float hem=1-smoothstep(.007,.007+dy,min(abs(p.y-.11),abs(p.y-.212)));
                    float stitch=step(.3,frac(26*p.x))*(1-smoothstep(.012,.051,dx));
                    ink=lerp(half3(.83,.651,.355),half3(.11,.13,.095),hem*(.52+.45*stitch));
                    alpha=.14+.55*strip;
                }
                else
                {
                    // 磨损较重的帆脚和角补片采用双经线亚麻。
                    float end=1-smoothstep(.116,.116+dy,abs(p.y-.5));
                    ink=lerp(half3(.68,.501,.213),half3(.024,.222,.22),end);
                    alpha=.75;
                }
                Light sun=GetMainLight();
                float day=_DriftWeather.z;
                float3 diffuse=lerp(float3(.13,.18,.25),float3(.61,.65,.61),day);
                float3 colour=ink*(diffuse+sun.color*saturate(dot(normalize(i.normal),sun.direction)));
                colour*=1+.092*weave-.10*_DriftWeather.w;
                #if defined(UNITY_COLORSPACE_GAMMA)
                    colour=LinearToSRGB(max(0,colour));
                #endif
                return half4(MixFog(colour,i.fog),alpha);
            }
            ENDHLSL
        }
    }
}
