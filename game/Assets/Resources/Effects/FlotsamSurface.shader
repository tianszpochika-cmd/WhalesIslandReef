Shader "Whalebone/FlotsamSurface"
{
    Properties
    {
        [HideInInspector] _OnDeck ("Dry deck", Float) = 0
        [HideInInspector] _DriftWeather ("Phase, wind, daylight and rain", Vector) = (0, .4, 1, 0)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" "RenderType"="Opaque" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull Off
            ZWrite On
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _DriftWeather;
                float _OnDeck;
            CBUFFER_END

            struct Attributes
            {
                float4 p : POSITION;
                float3 n : NORMAL;
                float4 colour : COLOR;
                float2 uv : TEXCOORD0;
                float2 surface : TEXCOORD1;
            };
            struct Varyings
            {
                float4 p : SV_POSITION;
                float3 local : TEXCOORD0;
                float3 normal : TEXCOORD1;
                float3 world : TEXCOORD2;
                float2 uv : TEXCOORD3;
                half4 tint : COLOR;
                float2 data : TEXCOORD4;
            };

            Varyings Vert(Attributes i)
            {
                Varyings o;
                float3 p = i.p.xyz;
                float u = i.surface.y;
                if (u > 0)
                {
                    float phase = _DriftWeather.x;
                    float wind = _DriftWeather.y;
                    float sway = sin(7.1*u-6*phase)+.41*sin(11.3*u-11*phase);
                    p.z += (.025+.097*wind)*u*sway;
                    p.y -= u*u*(.04+.27*(1-wind));
                    p.y += .023*u*sin(5.5*u-5*phase);
                    p.x -= .25*u*u*(1-wind);
                }
                o.local=p;
                o.world=TransformObjectToWorld(p);
                o.p=TransformWorldToHClip(o.world);
                o.normal=TransformObjectToWorldNormal(i.n);
                o.uv=i.uv;
                o.tint=i.colour;
                o.data=float2(i.surface.x, ComputeFogFactor(o.p.z));
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float phase = _DriftWeather.x;
                float day = _DriftWeather.z;
                float rain = _DriftWeather.w;
                float3 n = normalize(i.normal);
                float3 eye = GetWorldSpaceNormalizeViewDir(i.world);
                n = dot(n, eye)<0 ? -n : n;
                float3 albedo = SRGBToLinear(i.tint.rgb);
                float2 uv=i.uv;
                float detail=1-smoothstep(.004,.043,max(fwidth(uv.x),fwidth(uv.y)));
                float variation=1;
                float part=i.data.x;
                if (part < .5)
                {
                    // 长边沿木纹，水线以下为深色湿痕。
                    float knots=.008*sin(uv.x*14+uv.y*19)+.0021*sin(uv.x*39);
                    float band=(uv.y+knots)*290;
                    float fibre=sin(band+1.72*sin(band*.243))+.51*sin(2.53*band);
                    variation=.91+.18*fibre*detail+.05*sin(63*uv.y+uv.x*7);
                }
                else if (part < 1.5)
                    variation=.82+.23*detail*sin(113*uv.y+54*uv.x);
                else if (part < 2.5)
                    variation=.89+.24*detail*sin(uv.x*327+uv.y*114);
                else if (part < 3.5)
                    variation=.96+.09*detail*sin(uv.x*418)*cos(uv.y*348);

                float wet=1-smoothstep(.025,.212,i.local.y+.017*sin(13*i.local.x+5*i.local.z));
                wet*=1-_OnDeck;
                albedo*=variation*(1-.39*wet);
                Light sun=GetMainLight();
                float light=saturate(dot(n,sun.direction));
                float3 halfVector=normalize(sun.direction+eye+float3(0,0.0001,0));
                float metal=step(.5,part)*(1-step(1.5,part))+step(4.5,part);
                float glint=pow(saturate(dot(n,halfVector)),lerp(18,58,metal));
                float3 ambient=lerp(float3(.085,.144,.209),float3(.54,.62,.65),day);
                float3 lit=albedo*(ambient+sun.color*light);
                lit+=sun.color*glint*(.035+.19*metal+.08*wet+.062*rain);

                // 暖灯及近处帆布的反光，只影响这批漂货，不发出额外场景光源。
                float3 fromLamp=i.local-float3(-.132,.924,.114);
                float flicker=.965+.028*sin(17*phase)+.016*sin(9*phase);
                float glow=saturate(1-dot(fromLamp,fromLamp)*1.42);
                lit+=(1-_OnDeck)*albedo*float3(1,.565,.205)*glow*glow*(1.45-day)*flicker;
                if (part>3.5 && part<4.5)
                {
                    float edge=saturate(abs(fromLamp.y)*8.8);
                    float core=1-.61*edge*edge;
                    lit=lerp(float3(2.26,1.12,.196),float3(1.38,.65,.118),day)*flicker*core;
                }
                #if defined(UNITY_COLORSPACE_GAMMA)
                    lit=LinearToSRGB(max(0,lit));
                #endif
                return half4(MixFog(lit,i.data.y),1);
            }
            ENDHLSL
        }
    }
}
