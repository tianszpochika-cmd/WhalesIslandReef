Shader "Whalebone/HarborWater"
{
    Properties
    {
        [HideInInspector] _Ripples ("Ripples", 2D) = "gray" {}
        [HideInInspector] _SeaState ("Time, wind, rain, light", Vector) = (0, 4, 0, 1)
        [HideInInspector] _Boat ("Position and heading", Vector) = (0, 0, 0, 1)
        [HideInInspector] _MarineFog ("Fog and visibility", Vector) = (0,12000,0,0)
        [HideInInspector] _Speed ("Speed", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry+10" }
        Pass
        {
            Name "HarborForward"
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull Back
            ZWrite On
            // Bit two marks only visible water. MarineShallows reads it after opaque geometry.
            Stencil { Ref 4 WriteMask 4 Comp Always Pass Replace }

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_Ripples);
            SAMPLER(sampler_Ripples);
            CBUFFER_START(UnityPerMaterial)
                float4 _SeaState;
                float4 _Boat;
                float4 _Coast_santa_margarita;
                float4 _Coast_cove_village;
                float4 _Coast_reef_islet;
                float _Speed;
                float4 _MarineFog;
                float4 _Wash[8];
                float4 _WakeLife[8];
                float _WashCount;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 worldNormal : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 world : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
            };

            Varyings Vert(Attributes input)
            {
                Varyings o;
                o.world = TransformObjectToWorld(input.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.world);
                o.normalWS = input.worldNormal;
                return o;
            }

            // 泊位南侧浅滩和岛礁的示意色带。未提供地形时不生成岸线。
            float IslandDistance(float2 p, float4 coast)
            {
                if (coast.w <= 0 || coast.z <= 0) return 10000;
                float2 local = p - coast.xy;
                float beach = (length(local / coast.zw) - .928) * coast.w;
                float landing = length(max(abs(local - float2(0,coast.w-3)) - float2(2.8,3), 0));
                return max(0, min(beach, landing));
            }

            float ShoreDistance(float2 p)
            {
                return min(IslandDistance(p, _Coast_santa_margarita),
                    min(IslandDistance(p, _Coast_cove_village), IslandDistance(p, _Coast_reef_islet)));
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float2 p = i.world.xz;
                float phase = _SeaState.x;
                float wind = saturate(_SeaState.y / 14.0);
                float rain = _SeaState.z;
                float day = _SeaState.w;
                float range = distance(_WorldSpaceCameraPos, i.world);
                float2 r = float2(.8*p.x + .6*p.y, -.6*p.x + .8*p.y);
                float4 large = SAMPLE_TEXTURE2D(_Ripples, sampler_Ripples, r * float2(.073,.117) - phase * float2(5,14));
                float2 bent = p + .42 * (large.rg - .5);
                float4 crossWave = SAMPLE_TEXTURE2D(_Ripples, sampler_Ripples, bent * float2(.16,.25) + phase * float2(7,-19));
                float4 spray = SAMPLE_TEXTURE2D(_Ripples, sampler_Ripples, (r.yx + .14 * crossWave.rg) * .49 + phase * float2(-17,27));
                float2 secondary = large.rg - .5;
                secondary = float2(.8*secondary.x - .6*secondary.y, .6*secondary.x + .8*secondary.y);
                float fade = 1.0 - smoothstep(18, 150, range);
                float2 slope = secondary + (crossWave.rg - .5) * .79 + (spray.gr - .5) * (.49 + rain * .45);
                float3 n = normalize(float3(i.normalWS) + float3(slope.x, 0, slope.y) * (.29 + .24 * wind) * fade);
                float3 v = GetWorldSpaceNormalizeViewDir(i.world);
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.world));
                float shadow = lerp(sun.shadowAttenuation, 1, GetMainLightShadowFade(i.world));
                float sunPower = shadow * sun.distanceAttenuation * (1 - .75 * rain);
                float3 lightColor = min((float3)sun.color, 1.6);
                float3 reflected = GlossyEnvironmentReflection(reflect(-v, n), .16 + wind * .19, 1);
                #if defined(UNITY_COLORSPACE_GAMMA)
                    reflected = SRGBToLinear(reflected);
                #endif

                float shore = ShoreDistance(p);
                float patch = SAMPLE_TEXTURE2D(_Ripples, sampler_Ripples, p * .008).b;
                float shelf = 1 - smoothstep(1.5, 30, shore + 11 * (patch - .5));
                float sand = 1 - smoothstep(.3, 7.5, shore);
                float3 body = lerp(float3(.004,.064,.145), float3(.004,.335,.345), shelf);
                body = lerp(body, float3(.11,.58,.45), sand);
                // 浅滩透光随交错波纹聚散，远景与阴影中渐隐。
                float facets = saturate(1 - abs(large.b - crossWave.b) * 21);
                float caustics = facets * facets * (.24 + .76 * spray.b) * (sand + .38*shelf);
                body *= .70 + .60 * patch + (.26 * (large.b-.5) + .54*caustics*sunPower) * fade;
                body = lerp(body, float3(.055,.14,.175), rain * .72);
                float diffuse = saturate(dot(n, sun.direction));
                float3 irradiance = (.065 + .49 * day) + lightColor * (.23 + .44 * day) * diffuse * sunPower;
                // 夜间主方向光来自月亮，浅滩比深海保留更多漫射，避免把整片海统一抬亮。
                float lunar = day <= 0 ? smoothstep(0,.38,sun.direction.y) : 0;
                irradiance += lunar * float3(.043,.073,.122) * (.56+.44*shelf) * (1-.28*rain);
                body *= irradiance;

                // 水的垂直入射反射率约 2%。反射探针负责天空，大尺度法线来自同一物理帧。
                float nv = saturate(dot(n, v));
                float fresnel = .02 + .98 * pow(1 - nv, 5);
                float dusk = (1 - smoothstep(.0, .5, day)) * smoothstep(.0, .16, day) * (1 - rain);
                float3 sky = lerp(float3(.012,.027,.064), float3(.38,.65,.84), sqrt(day));
                sky = lerp(sky, float3(.88,.38,.165), dusk * .56);
                sky = lerp(sky, float3(.13,.195,.25) * (.1 + day), rain * .82);
                float3 reflection = lerp(sky, min(reflected, 1.3) * (.10 + .90 * day), .55);
                float moonPath = pow(saturate(dot(reflect(-v,n),sun.direction)),9);
                reflection += lunar * (float3(.009,.021,.044) + float3(.085,.14,.185)*moonPath) * (1-.62*rain);
                float3 color = lerp(body, reflection, fresnel);
                float nh = saturate(dot(n, SafeNormalize(v + sun.direction)));
                float sparkle = pow(nh, lerp(1800, 280, wind)) * 2.4 + pow(nh, 72) * .072;
                color += sparkle * lightColor * (sunPower * diffuse * fade);

                // 湿岸泡沫跟随水位。船首两侧的浪脊及船尾碎沫随航速增强，停车即消退。
                float streaks = smoothstep(.35,.78, large.b*.45 + crossWave.b*.32 + spray.a*.23);
                float wash = .87 + (large.b-.5)*1.5 + (i.world.y+.02)*2.5;
                float foam = (1 - smoothstep(.05, max(.13, wash), shore)) * (.32 + streaks);
                float2 toPixel = p - _Boat.xy;
                float aft = -dot(toPixel, _Boat.zw);
                float side = abs(dot(toPixel, float2(_Boat.w, -_Boat.z)));
                float rush = (1 - exp2(-1.5 * _Speed)) * smoothstep(.015, .28, _Speed);
                float vLine = abs(side - (.88 + .27*aft + (crossWave.b-.5)*.55));
                float bow = (1 - smoothstep(.035,.36,vLine)) * smoothstep(-2.25,-.9,aft);
                float stern = (1 - smoothstep(.25, 1.0 + .09*max(0, aft), side)) * smoothstep(1.6,2.55,aft);
                float wake = max(bow,stern) * (1 - smoothstep(2.5, 6 + 11*rush, aft));
                foam += rush * wake * (.13 + 1.08 * streaks) * (.62 + .76 * spray.a);
                // Short turbulent crests at the contact line, using signed distance to a tapered hull.
                [branch] if (_WashCount>0 && range<86)
                {
                    [loop] for(int a=0;a<min(8,(int)_WashCount);a++)
                    {
                        float4 wakeInfo = _Wash[a];
                        float4 pulse = _WakeLife[a];
                        float2 diff = p-wakeInfo.xy;
                        if (dot(diff,diff)>pulse.z) continue;
                        float along = dot(diff,wakeInfo.zw)*pulse.x;
                        float across = dot(diff,float2(wakeInfo.w,-wakeInfo.z))*pulse.x;
                        float thickness = pulse.w + .023*(large.b-.5);
                        across += .025*(crossWave.b-.5)+.016*(spray.a-.5);
                        float edge = length(float2(along*2,across/max(.015,thickness)));
                        float contact = 1-smoothstep(.08,.47,abs(edge-1.0));
                        float trail = (1-smoothstep(.005,.066,abs(abs(across)-thickness+along*.115))) *
                            (1-smoothstep(-.30,.24,along)) * smoothstep(-1.30,-.42,along);
                        float froth = (.045+.91*streaks)*(.36+.8*spray.a);
                        foam += pulse.y * (.46*contact+.51*trail)*froth;
                    }
                }
                color = lerp(color, float3(.78,.92,.89) * irradiance, saturate(foam));
                color = lerp(color, sky, smoothstep(65, 445 - 280*rain, range) * .76);
                #if defined(UNITY_COLORSPACE_GAMMA)
                    color = LinearToSRGB(max(color, 0));
                #endif
                // 海平线的雾与天空使用同一场景雾色。只在月照时对远水混合，保留近岸深浅与白天结果。
                float haze = lunar * smoothstep(67, 460 - 180 * rain, range);
                color = lerp(color, unity_FogColor.rgb, haze * .94);
                float oceanFade = (1 - exp(-3.912 * range / max(1,_MarineFog.y))) * saturate(_MarineFog.x);
                color = lerp(color,unity_FogColor.rgb,oceanFade);
                return half4(color, 1);
            }
            ENDHLSL
        }
    }
}
