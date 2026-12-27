Shader "Blackheads/Skin"
{
    Properties
    {
        _Albedo("Pigment", 2D) = "white" {}
        [Normal] _Normal("Sculpt", 2D) = "bump" {}
        _Surface("Occlusion / roughness / curvature", 2D) = "white" {}
        _Zones("Zones", 2D) = "black" {}
        _Micro("Micro height", 2D) = "gray" {}
        [HideInInspector] _Feather("Face contact", Float) = 0
        [Enum(Skin,0,Plug,1,Loop,2)] _Part("Part", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
        #include "Contact.hlsl"

        TEXTURE2D(_Albedo); SAMPLER(sampler_Albedo);
        TEXTURE2D(_Normal); SAMPLER(sampler_Normal);
        TEXTURE2D(_Surface); SAMPLER(sampler_Surface);
        TEXTURE2D(_Zones); SAMPLER(sampler_Zones);
        TEXTURE2D(_Micro); SAMPLER(sampler_Micro);

        struct Input
        {
            float4 position : POSITION;
            float3 normal : NORMAL;
            float4 tangent : TANGENT;
            float2 uv : TEXCOORD0;
            float4 profile : TEXCOORD1;
            half4 color : COLOR;
            float3 seat : TEXCOORD2;
            float3 lifted : TEXCOORD3;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };
        struct Varyings
        {
            float4 clipPos : SV_POSITION;
            float3 world : TEXCOORD0;
            half3 normal : TEXCOORD1;
            half4 tangent : TEXCOORD2;
            float2 uv : TEXCOORD3;
            half4 effect : TEXCOORD4;
            half4 pigment : TEXCOORD5;
        };

        Varyings Vert(Input v)
        {
            UNITY_SETUP_INSTANCE_ID(v);
            Varyings o;
            float3 position = v.position.xyz;
            float4 effect;
            if (_Part > 4.5)
            {
                float3 tilt;
                float shade;
                float press = PressureAt(v.profile.xyz,v.tangent.xyz,tilt,shade);
                position -= v.tangent.xyz*(.001*press*v.profile.w);
                effect = 0;
            }
            else if (_Part > 2.5)
            {
                int index = (int)v.profile.w;
                #if defined(UNITY_INSTANCING_ENABLED)
                    index = (int)unity_InstanceID + (int)_First;
                #endif
                float2 slots = Row(7,index).xy;
                int slot = (int)(_Part < 3.5 ? slots.x : slots.y);
                WaxPose(position,v.normal,v.color,v.profile.xyz,v.seat,v.lifted,slot,effect);
            }
            else Deform(position, v.normal, v.tangent, v.profile, effect);
            o.world = TransformObjectToWorld(position);
            o.clipPos = TransformWorldToHClip(o.world);
            o.normal = TransformObjectToWorldNormal(v.normal);
            o.tangent = half4(TransformObjectToWorldDir(v.tangent.xyz, false), v.tangent.w);
            o.uv = _Part > 2.5 && _Part < 4.5 ? v.position.xy : v.uv;
            o.pigment = v.color;
            o.effect = effect;
            return o;
        }

        // Four soft studio sources at the directions used for nose.blend.
        // Broad warm fill approximates light scattered beneath the surface.
        float Spec(float3 n, float3 view, float3 light, float exponent)
        {
            return pow(saturate(dot(n,normalize(view+light))),exponent);
        }

        half4 Shade(Varyings i) : SV_Target
        {
            float3 view = GetWorldSpaceNormalizeViewDir(i.world);
            float3 n = normalize(i.normal);
            float3 key = normalize(float3(-82,105,-70) - i.world*1000);
            float3 fill = normalize(float3(102,50,-70) - i.world*1000);
            float3 rim = normalize(float3(70,80,32) - i.world*1000);

            if (_Part > 4.5)
            {
                // Longitudinal brushed steel, polished lips and a satin grip.
                float3 reflection = reflect(-view,n);
                float band = dot(reflection,normalize(float3(.32,.88,-.22)));
                float flags = .16+.35*Bell((band-.58)/.28)+.48*Bell((band+.62)/.18);
                float grain = SAMPLE_TEXTURE2D(_Micro,sampler_Micro,i.uv*float2(1.7,.015)).r-.5;
                float bevel = smoothstep(.77,1,abs(i.uv.x))+.52*(1-smoothstep(.04,.31,i.uv.y));
                float strip = .24*Bell((i.uv.x-.43+band*.32)/.22) - .08*Bell((i.uv.x+.33)/.31);
                float3 steel = float3(.78,.89,1)*(flags+strip+.06*i.uv.x+.14*bevel+.23*grain);
                steel += (.26+bevel)*(.75*Spec(n,view,key,42)+.45*Spec(n,view,fill,51));
                float2 at = i.uv*float2(1.83,1);
                float shade = 0;
                [unroll] for (int j=0; j<9; j++)
                {
                    float4 load = _Tray[j];
                    float2 delta = (at-load.xy-float2(.04,-.075))/max(load.zw,.01);
                    shade = max(shade,step(.01,load.z)*exp(-1.06*dot(delta,delta)));
                }
                steel *= 1-.86*shade;
                float grip = smoothstep(12,12.35,i.uv.y);
                return half4(lerp(steel,float3(.035,.12,.135)+steel*.19,grip),1);
            }
            if (_Part > 1.5 && _Part < 2.5)
            {
                // Reflected strip lights and dark studio flags in polished steel.
                float3 reflected = reflect(-view,n);
                float band = abs(dot(reflected,normalize(float3(.3,1,.1))));
                float shine = .08 + .36*smoothstep(.04,.65,band)
                    + .55*Bell((band-.21)/.095) + .43*Bell((band-.86)/.11);
                float glint = Spec(n,view,key,42) + .8*Spec(n,view,fill,64);
                return half4(shine * float3(.83,.91,1) + glint, 1);
            }
            if (_Part > .5)
            {
                float light = .46 + .74*saturate(dot(n,key)) + .29*saturate(dot(n,fill))
                    + .33*saturate(dot(n,rim));
                float spec = .086*Spec(n,view,key,21) + .032*Spec(n,view,fill,35)
                    + .09*Spec(n,view,key,76) + .053*Spec(n,view,rim,34);
                float3 wax = i.pigment.rgb * float3(.97,1.04,1.36);
                if (_Part > 2.5)
                {
                    // Local coordinates survive pickup, camera motion and LOD.
                    float2 grain = i.uv*33+.34;
                    float fibre = SAMPLE_TEXTURE2D(_Micro,sampler_Micro,grain).r-.5;
                    float variation = SAMPLE_TEXTURE2D(_Micro,sampler_Micro,grain*.31+.17).r-.5;
                    float dark = 1-smoothstep(.04,.31,wax.r);
                    wax *= 1 + dark*(.42*variation+.26*fibre);
                    spec *= lerp(1, .77+.55*variation+.33*fibre, dark);
                    wax += dark*float3(.012,.006,.003);
                    spec += .043*dark*Spec(n,view,normalize(float3(-.25,.78,-1)),18);
                    float edgeTint = 1-smoothstep(.47,.82,i.pigment.a);
                    wax = lerp(wax,float3(.158,.068,.039),edgeTint*.51);
                    spec *= 1-.73*edgeTint;
                }
                float edge = saturate(dot(n,view));
                return half4((wax * light + .014)*(.76+.24*edge) + spec, 1);
            }

            float3 albedo = SAMPLE_TEXTURE2D(_Albedo,sampler_Albedo,i.uv).rgb;
            float3 surface = SAMPLE_TEXTURE2D(_Surface,sampler_Surface,i.uv).rgb;
            float oil = SAMPLE_TEXTURE2D(_Zones,sampler_Zones,i.uv).b;
            float3 map = UnpackNormal(SAMPLE_TEXTURE2D(_Normal,sampler_Normal,i.uv));
            float2 tile = i.uv * 12;
            float h = SAMPLE_TEXTURE2D(_Micro,sampler_Micro,tile).r;
            float hx = SAMPLE_TEXTURE2D(_Micro,sampler_Micro,tile + float2(1./512,0)).r;
            float hy = SAMPLE_TEXTURE2D(_Micro,sampler_Micro,tile + float2(0,1./512)).r;
            float2 bump = map.xy - (float2(hx,hy) - h) * (1.05 + oil*1.35);
            float3 t = normalize(i.tangent.xyz - n*dot(n,i.tangent.xyz));
            float3 b = cross(n,t) * i.tangent.w;
            float depth = i.effect.y;
            float flush = i.effect.x * (1-smoothstep(.65,1.96,i.effect.z));
            float detail = 1 - smoothstep(0,.075,depth);
            float3 fine = normalize(n + (bump.x*t + bump.y*b)*detail);
            float3 soft = normalize(lerp(n,fine,.27));
            float ao = lerp(.13,1,surface.r);
            float4 vis = i.pigment;
            float light = .055 + .19*vis.a + 1.01*vis.r*saturate(.19+.81*dot(soft,key))
                + .38*vis.g*saturate(.2+.8*dot(soft,fill)) + .43*vis.b*saturate(dot(soft,rim))
                + .09*vis.a*saturate(-soft.y);
            float3 diffuse = lerp(albedo, float3(.51,.28,.21), .24) * light * float3(1.05,1.20,1.39) * ao;
            diffuse *= lerp(float3(.64,.42,.35), 1, smoothstep(.15,.59,light));
            diffuse *= 1 + .21 * (h-.53)*detail;
            diffuse *= lerp(1, float3(.93,.54,.42), flush);
            float gloss = saturate(1-surface.g);
            float spec = (.068 + gloss*.16) * (vis.r*Spec(fine,view,key,14)
                + .52*vis.g*Spec(fine,view,fill,18) + .53*vis.b*Spec(fine,view,rim,21));
            spec += oil * .17 * (vis.r*Spec(fine,view,key,94) + .48*vis.g*Spec(fine,view,fill,108));
            float3 color = diffuse + spec*ao*detail;
            color *= 1 - i.effect.w;
            // Hide stretched micro detail inside the pocket. Keep the warm inner wall visible.
            float3 wall = float3(.44,.135,.078) * (.75 + .25*light) / (1 + depth*1.32);
            color = lerp(color,wall,smoothstep(0,.32,depth));
            return half4(color,1);
        }

        float3 _LightDirection;
        float4 Shadow(Input v) : SV_POSITION
        {
            Varyings o = Vert(v);
            return ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(o.world,o.normal,_LightDirection)));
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
            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling nolightprobe nolightmap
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
            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling nolightprobe nolightmap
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
            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling nolightprobe nolightmap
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
            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling nolightprobe nolightmap
            #pragma vertex Shadow
            #pragma fragment Depth
            ENDHLSL
        }
    }
}
