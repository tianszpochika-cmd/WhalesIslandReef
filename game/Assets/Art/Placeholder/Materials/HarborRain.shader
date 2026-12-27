Shader "Whalebone/HarborRain"
{
    Properties
    {
        [HideInInspector] _Flow ("Wind XZ, fall phase, seed", Vector) = (0,0,0,0)
        [HideInInspector] _Shower ("Rain, light, near clip", Vector) = (0,0,.3,0)
    }
    SubShader
    {
        Tags { "Queue"="Transparent+20" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            ZTest LEqual ZWrite Off Cull Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _Flow;
                float4 _Shower;
                float4x4 _TavernSpace;
            CBUFFER_END

            struct Varyings
            {
                float4 position : SV_POSITION;
                float2 corner : TEXCOORD0;
                half alpha : TEXCOORD1;
            };

            Varyings Vert(float3 cell : POSITION, float2 corner : TEXCOORD0)
            {
                Varyings o;
                float3 eye = _WorldSpaceCameraPos;
                float seed = _Flow.w;
                float r = frac(dot(cell,float3(39.73,15.57,74.67)) + seed*57.31);
                float shape = frac(dot(cell,float3(13.39,89.52,21.13)));
                float2 drift = _Flow.xy * (.33+.23*shape);
                // y 在世界格内周期下落。换格的两端都在透明区，近镜头处不闪烁。
                float cycles = 4 + floor(3*shape);
                float age = frac(cell.y + seed + _Flow.z*cycles);
                float y = (1-age)*24 - 3;
                float2 pos = (cell.xz + seed*float2(127,173))*32 + drift * (age-.5)*(12/cycles);
                float2 delta = (frac((pos-eye.xz)/32+.5)-.5)*32;
                float3 center = float3(eye.x+delta.x, y, eye.z+delta.y);
                float3 view = center-eye;
                float d = length(view);
                float3 fall = normalize(float3(drift.x,-2*cycles,drift.y));
                float3 right = SafeNormalize(cross(view,fall));
                float width = max(.003,d*.00088);
                float3 vertex = center + fall*(corner.y-.5)*(.17+.16*shape) + right*corner.x*width;
                float blend = smoothstep(_Shower.z+.48,_Shower.z+1.82,d)*(1-smoothstep(10,15.5,d));
                blend *= smoothstep(-.08,.18,y)*(1-smoothstep(17,20.5,y));
                float density = smoothstep(r*.93, r*.93+.07, _Shower.x);
                // 酒馆檐口投影随建筑旋转。按雨滴而非相机判断，门外的雨仍然可见。
                if (_Shower.w > .5)
                {
                    float3 p = mul(_TavernSpace, float4(center, 1)).xyz;
                    float edge = max(abs(p.x)-3.5, abs(p.z+.1)-3.1);
                    float shade = (1-smoothstep(-.07,.12,edge))*(1-smoothstep(2.94,3.15,p.y));
                    density *= 1-shade;
                }
                o.position = TransformWorldToHClip(vertex);
                o.corner = corner;
                o.alpha = blend*density*(.27+.25*shape);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half softness = saturate(1-abs(i.corner.x)) * saturate(1-abs(i.corner.y*2-1));
                half3 tint = lerp(half3(.53,.66,.84), half3(.82,.91,1), _Shower.y);
                return half4(tint, i.alpha*softness);
            }
            ENDHLSL
        }
    }
}
