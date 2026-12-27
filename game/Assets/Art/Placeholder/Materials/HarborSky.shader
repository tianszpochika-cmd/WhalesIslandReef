Shader "Whalebone/HarborSky"
{
    Properties
    {
        _MarineSky ("Cloud cover, fog", Vector) = (0,0,0,0)
        _Weather ("Light, rain, cloud phase, wind", Vector) = (.707,0,0,4)
        _SunVector ("Sun direction", Vector) = (.866,.476,-.155,0)
        _Drift ("Wind XZ, seed, time of day", Vector) = (4,0,0,.333)
        _Horizon ("Haze and twilight", Vector) = (.56,.68,.76,0)
    }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _Weather;
                float4 _MarineSky;
                float4 _SunVector;
                float4 _Drift;
                float4 _Horizon;
            CBUFFER_END

            struct Varyings { float4 clip : SV_POSITION; float3 dir : TEXCOORD0; };

            Varyings Vert(float4 position : POSITION)
            {
                Varyings o;
                o.clip = TransformObjectToHClip(position.xyz);
                o.dir = position.xyz;
                return o;
            }

            float Hash(float2 p)
            {
                float3 q = frac(p.xyx * float3(.1031,.0973,.1099));
                q += dot(q,q.yzx+33.33);
                return frac((q.x+q.y)*q.z);
            }

            float Noise(float2 p)
            {
                float2 b = floor(p);
                float2 f = frac(p);
                f = f*f*(3-2*f);
                return lerp(lerp(Hash(b),Hash(b+float2(1,0)),f.x),
                            lerp(Hash(b+float2(0,1)),Hash(b+1),f.x),f.y);
            }

            float Bank(float2 p)
            {
                float value = 0;
                float weight = .53;
                [unroll] for (int i=0;i<5;++i)
                {
                    value += weight*Noise(p);
                    p = mul(float2x2(1.61,1.18,-1.18,1.61),p) + 31.7;
                    weight *= .49;
                }
                return value;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float3 v = normalize(i.dir);
                float h = max(0,v.y);
                float3 sun = normalize(_SunVector.xyz);
                float facing = dot(v,sun);
                float day = saturate(_Weather.x);
                float rain = saturate(_Weather.y);
                float gale = smoothstep(8,14,_Weather.w);
                float dusk = saturate(_Horizon.w);
                float warmth = dusk*(.48+.52*saturate(facing));
                float3 horizon = lerp(_Horizon.rgb, float3(.47,.43,.56), dusk*saturate(-facing)*.75);
                float3 zenith = lerp(float3(.028,.061,.136),float3(.068,.336,.62),day);
                zenith = lerp(zenith,float3(.125,.192,.328),dusk*.87);
                // 月光穿过薄云的漫散射保留天空层次，雨云下仍比晴夜暗。
                float lunar = smoothstep(0,.38,-sun.y);
                zenith += lunar*float3(.025,.051,.082);
                float3 sky = lerp(horizon,zenith,smoothstep(0,.81,sqrt(h)));
                sky += float3(.31,.105,.031)*warmth*(1-smoothstep(.04,.33,h));
                float2 uv = v.xz / (.088+h);
                float2 p = uv * float2(1.38,1.55) + _Drift.z * float2(613,709);
                // 交叠两个错开半周期的云场。周期开头与末尾权重为零，快进与读档没有历史依赖。
                float a = _Weather.z;
                float b = frac(a+.5);
                float weight = .5-.5*cos(6.2831853*a);
                float2 offset = _Drift.xy * .46;
                float bank = lerp(Bank(p+37.4-offset*(b-.5)),Bank(p-offset*(a-.5)),weight);
                bank = .5 + (bank-.5)*(1+1.06*weight*(1-weight));
                float overcast = saturate(_MarineSky.x) * (1-rain);
                float cover = smoothstep(.468-.224*rain-.132*gale-.175*overcast,
                    .663-.20*rain-.095*gale-.142*overcast,bank);
                cover *= smoothstep(.01,.12,h);
                float edge = 4*cover*(1-cover);
                float3 cloud = lerp(float3(1,.987,.943),float3(.47,.61,.751),smoothstep(.485,.827,bank));
                cloud = lerp(cloud, float3(.259,.336,.421), .68*rain+.14*gale);
                cloud = lerp(cloud, float3(1,.54,.286), warmth*(1-rain));
                cloud *= .152+.838*day+.40*dusk;
                cloud += (.08+.06*rain)*edge*float3(.79,.86,.96)*day;
                cloud -= smoothstep(.61,.87,bank)*float3(.078,.059,.037)*rain;
                cloud += float3(.26,.20,.135)*edge*pow(saturate(facing),6)*(day+dusk)*(1-rain);

                // 星点沿日周旋转。月亮只是夜间方位参照，不在表现层决定日期或潮位。
                float angle = 6.2831853*_Drift.w;
                float2 stars = mul(float2x2(cos(angle),sin(angle),-sin(angle),cos(angle)), v.xz/(1+h))*239;
                float2 starCell = floor(stars);
                float starSeed = Hash(starCell);
                float2 radial = frac(stars)-.5;
                float star = step(.986,starSeed) * (1-smoothstep(.07,.30,length(radial)));
                sky += star*.72*smoothstep(.04,.31,-sun.y)*smoothstep(.08,.45,h);
                float disc = smoothstep(.99989,.99994,facing);
                float moon = smoothstep(.99974,.99983,-facing);
                sky += float3(1,.82,.57)*(disc*1.45+pow(saturate(facing),39)*.34)*(1-rain)*smoothstep(-.04,.01,sun.y);
                sky += float3(.65,.76,1)*(moon*.98+pow(saturate(-facing),46)*.125)*(1-rain)*smoothstep(.02,.20,-sun.y);
                float moonGlow = pow(saturate(-facing),5);
                cloud += lunar*(float3(.006,.043,.094) + moonGlow*float3(.04,.067,.106))*(1-.28*rain);
                cloud = lerp(cloud,cloud*float3(.65,.72,.79),overcast);
                sky = lerp(sky,cloud,cover*.97);
                sky = lerp(sky,float3(.22,.32,.409)*(.24+.80*day),rain*.30);
                float cloudVeil = _MarineSky.y * (1 - .13*smoothstep(.05,.68,v.y));
                float3 dome = lerp(horizon,sky,smoothstep(-.01,.05,v.y));
                return half4(lerp(dome,unity_FogColor.rgb,cloudVeil),1);
            }
            ENDHLSL
        }
    }
}
