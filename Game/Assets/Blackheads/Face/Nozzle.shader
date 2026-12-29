Shader "Blackheads/Nozzle"
{
    Properties
    {
        [HideInInspector] _Solid("Housing", Float) = 0
        [HideInInspector] _Support("Contact sectors", Float) = 0
        [HideInInspector] _Single("Simulated inner wall", Float) = 0
        [HideInInspector] _Src("Source blend", Float) = 5
        [HideInInspector] _Dst("Destination blend", Float) = 10
        [HideInInspector] _Cull("Cull", Float) = 0
        [HideInInspector] _ZWrite("Depth write", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent+10" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "Nozzle"
            Cull [_Cull]
            ZWrite [_ZWrite]
            Blend [_Src] [_Dst]
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Shade
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Support, _Single, _Solid;
            CBUFFER_END

            struct Varyings
            {
                float4 clipPos : SV_POSITION;
                float3 localMM : TEXCOORD0;
                half3 normal : TEXCOORD1;
                float3 view : TEXCOORD2;
                half4 color : TEXCOORD3;
                half seated : TEXCOORD4;
            };

            Varyings Vert(float3 p : POSITION, float3 n : NORMAL, float2 uv : TEXCOORD0, half4 color : COLOR)
            {
                Varyings o;
                // Compute on the section vertices so sector 23 blends into 0
                // without an interpolated UV crossing the other 22 sectors.
                uint bit = (uint)uv.x;
                uint bits = (uint)_Support;
                float a = (bits >> bit) & 1u;
                float b = (bits >> ((bit+1u)%24u)) & 1u;
                o.seated = lerp(a,b,smoothstep(0,1,frac(uv.x)));
                o.localMM = p*1000;
                float3 world = TransformObjectToWorld(p);
                o.clipPos = TransformWorldToHClip(world);
                o.view = GetWorldSpaceViewDir(world);
                n.xy += float2(-n.y,n.x)*(.13*uv.y*color.a);
                o.normal = TransformObjectToWorldNormal(n);
                o.color = half4(color.rgb,uv.y);
                return o;
            }

            half4 Shade(Varyings i) : SV_Target
            {
                half3 n = normalize(i.normal);
                float3 v = normalize(i.view);
                half3 light = normalize(half3(-.57h,.72h,-.53h));
                if (_Solid > .5)
                {
                    half ndl = saturate(dot(n,light));
                    half broad = saturate(dot(n,SafeNormalize(v+light)));
                    broad *= broad;
                    broad *= broad;
                    broad *= broad;
                    half3 matte = i.color.rgb*(.43h+.58h*ndl);
                    return half4(matte+half3(.13h,.15h,.16h)*broad*broad,1);
                }

                // Two narrow softboxes, independent of the broad skin light.
                // Keep the line of sight to the working point clear at oblique angles.
                half3 r = reflect(-v,n);
                half box = 1-smoothstep(.03h,.135h,abs(r.x+.55h));
                half glint = box*saturate(.6h+.5h*r.y);
                glint += .56h*(1-smoothstep(.025h,.09h,abs(r.x-.78h)))*saturate(.5h-r.y);
                float3 localView = TransformWorldToObjectDir(v);
                float offset = length(cross(i.localMM,localView));
                half edge = 1-saturate(abs(dot(n,v)));
                half fresnel = edge*edge*edge;
                // Keep the contact band attached to the rounded lip as it flexes.
                half lip = 1-smoothstep(.04,.31,i.color.a);
                half contact = lip*i.seated;
                // At a single layer, suggest the second boundary of the wall
                // with a thin inner contour on the rounded foot.
                half inside = _Single*lip*(1-smoothstep(3.015,3.10,length(i.localMM.xy)));
                half3 tint = lerp(half3(.46h,.77h,.83h),half3(.055h,.17h,.20h),saturate(fresnel+contact));
                half3 color = lerp(tint,half3(1.05h,1.12h,1.14h),glint);
                half alpha = .026h+.24h*fresnel+.31h*glint+.13h*lip+.18h*contact+.30h*inside;
                alpha *= .08h+.92h*smoothstep(.83,2.50,offset);
                return half4(color,min(.82h,alpha));
            }
            ENDHLSL
        }
    }
}
