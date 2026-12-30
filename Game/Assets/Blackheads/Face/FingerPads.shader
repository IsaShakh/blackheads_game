Shader "Blackheads/FingerPads"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        struct Output
        {
            float4 clipPos : SV_POSITION;
            float3 world : TEXCOORD0;
            half3 normal : TEXCOORD1;
            float3 rest : TEXCOORD2;
        };

        // The sealed shell is already deformed on the CPU, including the sole.
        Output Vert(float3 p : POSITION, float3 n : NORMAL, float3 rest : TEXCOORD0)
        {
            Output o;
            o.world = TransformObjectToWorld(p);
            o.clipPos = TransformWorldToHClip(o.world);
            o.normal = TransformObjectToWorldNormal(n);
            o.rest = rest;
            return o;
        }

        half4 Satin(Output i) : SV_Target
        {
            float3 n = normalize(i.normal);
            float3 v = GetWorldSpaceNormalizeViewDir(i.world);
            float3 key = normalize(float3(-82,105,-70)-i.world*1000);
            float3 fill = normalize(float3(102,50,-70)-i.world*1000);
            float k = saturate(.28+.72*dot(n,key));
            float f = saturate(.28+.72*dot(n,fill));
            float rim = 1-saturate(dot(n,v));
            // Rest coordinates in mm keep the fine glove grain registered while flattening.
            float2 uv = (i.rest.xy + float2(.23,-.52)*i.rest.z)*22;
            float2 cell = floor(uv);
            float3 p = frac(cell.xyx*float3(.1031,.1030,.0973));
            p += dot(p,p.yzx+33.33);
            float grain = (frac((p.x+p.y)*p.z)-.5)*(1-smoothstep(.35,1.3,length(fwidth(uv))));
            float h = saturate(dot(n,SafeNormalize(key+v)));
            float g = saturate(dot(n,SafeNormalize(fill+v)));
            float sheen = .19*pow(h,32)+.085*pow(h,112)+.095*pow(g,39);
            float horizon = dot(n,v);
            sheen += .105*exp2(-38*(horizon-.46)*(horizon-.46))*(.2+.8*k);
            float3 milk = lerp(float3(.67,.54,.49),float3(.84,.827,.789),smoothstep(.2,2.4,i.rest.z));
            float3 light = float3(.24,.245,.27)+.56*k+float3(.19,.21,.23)*f;
            float occlusion = smoothstep(.1,2.9,i.rest.z);
            float3 color = (milk*light + sheen + float3(.08,.09,.11)*rim*rim)*(.64+.36*occlusion);
            return half4(color*(1+.036*grain),1);
        }

        half4 Depth(Output i) : SV_Target { return 0; }
        half4 Normals(Output i) : SV_Target { return half4(normalize(i.normal),0); }
        ENDHLSL
        Pass
        {
            Name "Satin"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Satin
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Depth
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormals" }
            HLSLPROGRAM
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
            #pragma vertex Vert
            #pragma fragment Depth
            ENDHLSL
        }
    }
}
