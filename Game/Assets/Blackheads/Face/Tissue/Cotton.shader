Shader "Blackheads/Cotton"
{
    Properties
    {
        _Nonwoven("Nonwoven (height, fibre, roughness)", 2D) = "gray" {}
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
        #include "../PlugShadow.hlsl"
        TEXTURE2D(_Nonwoven); SAMPLER(sampler_Nonwoven);
        CBUFFER_START(UnityPerMaterial)
            float4 _Ink;
            float _Studio;
            float4 _Feet[3], _Caps[3];
        CBUFFER_END

        struct Input
        {
            float4 position : POSITION;
            float3 normal : NORMAL;
            float4 rest : TEXCOORD0;
            float4 axis : TEXCOORD1;
            float shadow : COLOR;
        };
        struct Varyings
        {
            float4 clipPos : SV_POSITION;
            float3 world : TEXCOORD0;
            half3 normal : TEXCOORD1;
            float4 rest : TEXCOORD2;
            half4 blend : TEXCOORD3;
        };

        Varyings Vert(Input v)
        {
            Varyings o;
            o.world = TransformObjectToWorld(v.position.xyz);
            o.clipPos = TransformWorldToHClip(o.world);
            o.normal = TransformObjectToWorldNormal(v.normal);
            o.rest = v.rest;
            if (v.axis.w > .99)
            {
                float shadow = v.shadow;
                [unroll] for (int j=0; j<3; ++j)
                    shadow = max(shadow,PlugShadow(v.position.xyz,_Feet[j],_Caps[j]));
                o.rest.w *= 1-.64*shadow;
            }
            // Bind box projection and blend to the unloaded sheet, even at a cut.
            half3 b = v.axis.xyz*v.axis.xyz;
            o.blend = half4(b*b,v.axis.w);
            return o;
        }

        half4 Shade(Varyings i) : SV_Target
        {
            float3 uv = i.rest.xyz/10.24;
            half3 w = i.blend.xyz / max(.001,dot(i.blend.xyz,half3(1,1,1)));
            half3 fibre = SAMPLE_TEXTURE2D(_Nonwoven,sampler_Nonwoven,uv.zy).rgb*w.x
                        + SAMPLE_TEXTURE2D(_Nonwoven,sampler_Nonwoven,uv.xz).rgb*w.y
                        + SAMPLE_TEXTURE2D(_Nonwoven,sampler_Nonwoven,uv.xy).rgb*w.z;
            half pulp = SAMPLE_TEXTURE2D(_Nonwoven,sampler_Nonwoven,uv.xz*.21+uv.y*.1).b;
            float3 v = GetWorldSpaceNormalizeViewDir(i.world);
            float3 n = normalize(i.normal);
            // Surface gradient in physical units, independent of screen zoom.
            float3 p = i.world*1000;
            float3 dx = ddx(p), dy = ddy(p);
            float3 a = cross(dy,n), b = cross(n,dx);
            float det = dot(dx,a);
            float h = (.57*.028)*(fibre.r+.65*pulp);
            float3 slope = (ddx(h)*a+ddy(h)*b)*sign(det)/max(1e-7,abs(det));
            float3 fine = normalize(n - slope*rsqrt(1+dot(slope,slope)));
            half3 key = normalize(lerp(float3(-82,105,-70),float3(-45,12,-21),_Studio)-p);
            half3 fill = normalize(lerp(float3(102,50,-70),float3(30,-12,-30),_Studio)-p);
            half3 rim = normalize(lerp(float3(70,80,32),float3(24,24,8),_Studio)-p);
            half ao = saturate(i.rest.w);
            half3 soft = lerp(n,fine,.37);
            half light = .32 + .75*saturate(.25+.75*dot(key,soft))
                       + .24*saturate(.24+.76*dot(fill,soft)) + .29*saturate(dot(rim,soft));
            half roughness = .59+.23*fibre.b;
            half sheen = .14*pow(1-saturate(dot(n,v)),2) +
                .065*pow(saturate(dot(fine,normalize(key+v))),10/roughness);
            half value = .59+.20*fibre.g+.11*(pulp-.5);
            half3 color = half3(1,.98,.94)*value*light;
            float r = length(i.rest.xz-_Ink.xy)/1.30;
            float edge = max(.01,fwidth(r));
            half ink = _Ink.z * step(.99,i.blend.w) *
                (1-smoothstep(.34-edge,.34+edge,r)+smoothstep(.65-edge,.65+edge,r)-smoothstep(1-edge,1+edge,r));
            color *= lerp(1,half3(.048,.15,.46),ink);
            color += sheen*(1-.85*ink);
            return half4(color*(.10+.90*ao*ao),1);
        }

        float3 _LightDirection;
        float4 Shadow(Input v) : SV_POSITION
        {
            Varyings i = Vert(v);
            return ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(i.world,i.normal,_LightDirection)));
        }
        half4 Depth() : SV_Target { return 0; }
        half4 Normals(Varyings i) : SV_Target { return half4(normalize(i.normal),0); }
        ENDHLSL
        Pass
        {
            Name "Forward"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Shade
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ColorMask R
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Depth
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormals" }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Normals
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ColorMask 0
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Shadow
            #pragma fragment Depth
            ENDHLSL
        }
    }
}
