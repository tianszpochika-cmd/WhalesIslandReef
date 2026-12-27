Shader "Whalebone/MarineShallows"
{
    Properties
    {
        [HideInInspector] _BaseMap ("Animal skin", 2D) = "white" {}
        [HideInInspector] _Tide ("Local waterline, day, haze, time", Vector) = (0,1,0,0)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent-30" }
        Pass
        {
            Name "UnderSurface"
            Tags { "LightMode"="UniversalForwardOnly" }
            // Only where the visible, depth-writing ocean is in front of this body.
            Stencil { Ref 4 ReadMask 4 Comp Equal Pass Keep }
            Cull Back ZTest Greater ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _Tide;
            CBUFFER_END
            struct Attributes { float4 position: POSITION; float3 normal: NORMAL; float2 uv: TEXCOORD0; };
            struct Varyings { float4 pos: SV_POSITION; float3 world: TEXCOORD0; float3 normal: TEXCOORD1; float2 uv: TEXCOORD2; };
            Varyings Vert(Attributes i)
            {
                Varyings o;
                o.world=TransformObjectToWorld(i.position.xyz);
                o.normal=TransformObjectToWorldNormal(i.normal);
                o.pos=TransformWorldToHClip(o.world);
                o.uv=i.uv;
                return o;
            }
            half4 Frag(Varyings i):SV_Target
            {
                float3 toCamera = _WorldSpaceCameraPos-i.world;
                float range = length(toCamera);
                float up = saturate(toCamera.y/max(.01,range));
                float depth = max(0,_Tide.x-i.world.y);
                float optical = depth/max(.28,up);
                float transmission = (1-smoothstep(20,78,range))*(1-.6*_Tide.z)*(.38+.62*_Tide.y);
                float alpha = (.48+.41*up)*exp2(-1.32*optical)*transmission;
                float sun = .48+.52*saturate(normalize(i.normal).y);
                half3 skinColor = SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,i.uv).rgb;
                #if defined(UNITY_COLORSPACE_GAMMA)
                    skinColor=SRGBToLinear(skinColor);
                #endif
                float2 p=i.world.xz;
                float bands=sin(11*p.x+6*p.y+_Tide.w)+sin(7*p.y-5*p.x+2*_Tide.w);
                float shimmer=1+.42*pow(saturate(.5*bands),6);
                half3 scatter=half3(.002,.036,.057);
                half3 lit=(scatter+skinColor*half3(.13,.38,.43)*sun*shimmer)*(.24+.76*_Tide.y);
                #if defined(UNITY_COLORSPACE_GAMMA)
                    lit=LinearToSRGB(max(0,lit));
                #endif
                return half4(lit,alpha);
            }
            ENDHLSL
        }
    }
}
