Shader "Whalebone/RivalSurface"
{
    Properties
    {
        _BaseMap ("Original canvas and timber", 2D) = "white" {}
        _BaseColor ("Livery", Color) = (1,1,1,1)
        [HideInInspector] _RivalPart ("Part", Float) = 0
        [HideInInspector] _Cull ("Cull", Float) = 2
        [HideInInspector] _SeaLight ("Sun, rain, visibility, colors struck", Vector) = (1,0,1,0)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" "RenderType"="Opaque" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull [_Cull]
            ZWrite On
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST, _SeaLight;
                half4 _BaseColor;
                float _RivalPart, _Cull;
            CBUFFER_END
            struct Interpolators
            {
                float4 pos : SV_POSITION;
                float3 normal : TEXCOORD0;
                float2 uv : TEXCOORD1;
                float3 world : TEXCOORD2;
                float fog : TEXCOORD3;
            };

            Interpolators Vert(float4 p : POSITION, float3 n : NORMAL, float2 uv : TEXCOORD0)
            {
                Interpolators o;
                o.world=TransformObjectToWorld(p.xyz);
                o.pos=TransformWorldToHClip(o.world);
                o.normal=TransformObjectToWorldNormal(n);
                o.uv=TRANSFORM_TEX(uv,_BaseMap);
                o.fog=ComputeFogFactor(o.pos.z);
                return o;
            }

            // 原船的 4×4 图集。保留旧织纹、缝线、桁杆、补丁和污渍。
            half3 DyeCanvas(half3 atlas, float band, float2 p, float jib)
            {
                if(abs(band-8)>1.1) return atlas;
                float2 pixel=fwidth(p);
                float seam=min(abs(p.y-.125),abs(p.y-.866));
                float cord=1-smoothstep(.008,.008+pixel.y,seam);
                float stitch=step(.38,frac(30*p.x))*(1-smoothstep(.012,.040,pixel.x));
                half3 ochre=half3(.56,.066,.022);
                half3 plum=half3(.139,.025,.098);
                half3 rope=half3(.89,.536,.193);
                half3 body=lerp(ochre,plum,jib);
                half3 trim=lerp(plum,ochre,jib);
                if (band<7.5) body=lerp(trim,rope,.48+.26*step(.7,p.y));
                else if (band>8.5) body=trim;
                else
                {
                    float binding=1-smoothstep(.029,.03+pixel.y,abs(p.y-.122));
                    body=lerp(body,trim,.42*binding);
                    body=lerp(body,rope,cord*(.19+.42*stitch));
                }
                float wear=saturate(dot(atlas,half3(.32,.55,.13))*.96);
                float weave=sin(272*p.x)*cos(309*p.y)*(1-smoothstep(.003,.011,max(pixel.x,pixel.y)));
                return body*(.29+1.11*wear+.107*weave);
            }

            // 旗号为两枚空心菱，边缘缝赭色补强带。不使用真实阵营旗帜。
            half3 Pennant(float2 p)
            {
                half3 field=lerp(half3(.58,.025,.014),half3(.24,.01,.008),step(p.x,.225));
                float trim=min(min(p.x,1-p.x),min(p.y,1-p.y));
                float seam=1-smoothstep(.030,.036,trim);
                float2 q=abs((p-float2(.466,.5))*float2(2.64,1));
                float diamond=abs(q.x-.21)+q.y;
                float ornament=1-smoothstep(.049,.05+fwidth(diamond),abs(diamond-.254));
                float fibre=sin(361*p.x)*cos(158*p.y)*(1-smoothstep(.003,.015,fwidth(p.x)));
                return lerp(field,half3(.966,.699,.304),max(ornament,seam))*(.98+.074*fibre);
            }

            half4 Frag(Interpolators i) : SV_Target
            {
                if (_SeaLight.z < 1)
                {
                    float3 noise=frac(floor(i.pos.xyx)*float3(.1031,.1030,.0973));
                    noise+=dot(noise,noise.yzx+33.33);
                    clip(_SeaLight.z-frac((noise.x+noise.y)*noise.z)-.00001);
                }
                half3 color=SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,i.uv).rgb*_BaseColor.rgb;
                #if defined(UNITY_COLORSPACE_GAMMA)
                    color=SRGBToLinear(color);
                #endif
                float2 cell=i.uv*4;
                float band=4*floor(cell.y)+floor(cell.x);
                if (_RivalPart>4.5) color=Pennant(i.uv);
                else if (_RivalPart>2.5 && _RivalPart<3.5)
                {
                    // 原桅顶静态双色飘带是黄铜格和红格。此处改由独立的活动旗绘制。
                    clip(abs(band-6.5)-.75);
                }
                else if (_RivalPart>.5 && _RivalPart<2.5)
                    color=DyeCanvas(color,band,frac(cell),step(1.5,_RivalPart));
                else if (_RivalPart<.5 && band==1)
                    color=half3(.134,.025,.089)*(.61+2*color.g);
                float3 n=normalize(i.normal);
                float3 eye=GetWorldSpaceNormalizeViewDir(i.world);
                n=dot(n,eye)<0 ? -n : n;
                Light sun=GetMainLight();
                float diffuse=saturate(dot(n,sun.direction));
                float3 ambient=lerp(float3(.109,.135,.187),float3(.59,.624,.676),_SeaLight.x);
                float wet=_SeaLight.y;
                float sheen=pow(saturate(dot(n,normalize(eye+sun.direction+float3(.001,0,0)))),27);
                float3 lit=color*(ambient+sun.color*diffuse)*(1-.14*wet)+sun.color*sheen*(.022+.095*wet);
                #if defined(UNITY_COLORSPACE_GAMMA)
                    lit=LinearToSRGB(max(0,lit));
                #endif
                lit=lerp(lit,unity_FogColor.rgb,smoothstep(0,1,1-_SeaLight.z)*.62);
                return half4(MixFog(lit,i.fog),1);
            }
            ENDHLSL
        }
    }
}
