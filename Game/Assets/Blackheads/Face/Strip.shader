Shader "Blackheads/Strip"
{
    Properties
    {
        [HideInInspector] _Fold("Fronts in mm, dry fraction, reverse", Vector) = (0,0,0,0)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "Paper"
            Tags { "LightMode"="UniversalForward" }
            Cull Back
            ZWrite On
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Shade
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Fold;
            CBUFFER_END

            struct Varyings
            {
                float4 clipPos : SV_POSITION;
                float3 world : TEXCOORD0;
                half3 normal : TEXCOORD1;
                float3 uv : TEXCOORD2;
                half shadow : TEXCOORD3;
            };

            Varyings Vert(float3 p : POSITION, float3 n : NORMAL, float3 uv : TEXCOORD0, half4 color : COLOR)
            {
                Varyings o;
                o.world = TransformObjectToWorld(p);
                o.clipPos = TransformWorldToHClip(o.world);
                o.normal = TransformObjectToWorldNormal(n);
                o.uv = uv;
                o.shadow = color.r;
                return o;
            }

            // Fixed on the fabric, including through the turn. Filter the fine
            // fibres out of the phone overview before they shimmer in motion.
            float Grain(float2 uv)
            {
                float2 tile = floor(uv);
                float2 t = frac(uv);
                t = t*t*(3-2*t);
                float4 seed = dot(tile,float2(41,173)) + float4(0,41,173,214);
                float4 h = frac(seed*.1031);
                h *= h+33.33;
                h = frac(h*(h+h));
                return lerp(lerp(h.x,h.y,t.x),lerp(h.z,h.w,t.x),t.y)-.5;
            }

            half4 Shade(Varyings i) : SV_Target
            {
                float2 p = i.uv.xy;
                float back = 1-step(.5,i.uv.z);
                float edge = step(1.5,i.uv.z);
                float front = 1-back-edge;
                float grain = Grain(p*float2(5,9));
                float2 fibre = float2(9*p.x,37*p.y+5*p.x+grain);
                grain += .75*Grain(fibre)*(1-smoothstep(.35,1.3,length(fwidth(fibre))));
                float3 n = normalize(i.normal);
                float3 v = normalize(GetWorldSpaceViewDir(i.world));
                float3 key = normalize(float3(-82,105,-70)-i.world*1000);
                float3 fill = normalize(float3(102,50,-70)-i.world*1000);
                float light = .51+.45*saturate(dot(n,key))+.24*saturate(dot(n,fill));
                float grazing = 1-saturate(dot(n,v));
                float sheen = pow(saturate(dot(n,SafeNormalize(key+v))),10+22*back);
                float wet = front*(1-_Fold.z);
                float streak = p.x+.37*p.y-4.2 + 1.8*dot(n,fill-v);
                float gloss = exp2(-.52*streak*streak)*(.21+.12*grain);
                float3 ivory = float3(.87,.833,.759)*(1-.11*back-.22*edge);
                ivory *= 1+grain*(.068-.036*back)-.08*wet;
                float3 color = ivory*light + (.051+.053*back)*sheen + .042*grazing*grazing;
                color += wet*(gloss+.15*sheen)*float3(.88,.96,1);

                // Occlusion inside the fold belongs to the upper layer only.
                // The portrait shader separately receives the footprint on skin.
                float f = lerp(_Fold.x,_Fold.y,saturate(.5+.25*p.y));
                float s = p.x-f;
                float cover = smoothstep(-.8,.15,s)*(1-smoothstep(0,2,s));
                color *= 1-.34*front*(1-_Fold.w)*smoothstep(0,.95,f)*cover;
                color *= 1-.47*i.shadow;
                return half4(color,1);
            }
            ENDHLSL
        }
    }
}
