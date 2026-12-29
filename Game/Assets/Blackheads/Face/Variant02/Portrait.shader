Shader "Blackheads/Portrait"
{
    Properties
    {
        [HideInInspector] _PartSrcBlend("Source blend", Float) = 1
        [HideInInspector] _PartDstBlend("Destination blend", Float) = 0
        [HideInInspector] _PartZWrite("Depth write", Float) = 1
        _Albedo("Pigment",2D) = "white" {}
        [Normal] _Normal("Sculpt",2D) = "bump" {}
        _Surface("AO / roughness / curvature",2D) = "white" {}
        _Film("Specular / coat / coat roughness / scatter",2D) = "gray" {}
        _Zones("Access / softness / oil",2D) = "black" {}
        [HideInInspector] _ForeheadMask("Forehead coverage",2D) = "black" {}
        [HideInInspector] _ForeheadEnabled("Forehead present",Float) = 0
        _MicroHeight("Rest height",2D) = "gray" {}
        _Edges("Cheek strips",2D) = "gray" {}
        _Macro("Face detail",2D) = "gray" {}
        _Central("Nose detail",2D) = "gray" {}
        [HideInInspector] _Micro("Wax grain",2D) = "gray" {}
        [HideInInspector] _Feather("Face contact", Float) = 1
        [HideInInspector] _Reference("Full sampling", Float) = 0
        [HideInInspector] _Diagnostic("Inspect", Float) = 0
        [HideInInspector] _Part("Geometry", Float) = 0
        [HideInInspector] _Contact("Loop centre and pressure", Vector) = (0,0,0,0)
        [HideInInspector] _Axis("Loop normal", Vector) = (0,0,0,0)
        [HideInInspector] _Blade("Blade centre and load", Vector) = (0,0,0,0)
        [HideInInspector] _Across("Blade edge", Vector) = (0,0,0,0)
        [HideInInspector] _Travel("Blade tangent", Vector) = (0,0,0,0)
        [HideInInspector] _Vacuum("Nozzle centre and lift", Vector) = (0,0,0,0)
        [HideInInspector] _VacuumAxis("Nozzle axis and rim contact", Vector) = (0,0,0,0)
        [HideInInspector] _VacuumTangent("First sample and support bits", Vector) = (0,0,0,0)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
        #include "../Contact.hlsl"
        TEXTURE2D(_Albedo); SAMPLER(sampler_Albedo);
        TEXTURE2D(_Normal);
        TEXTURE2D(_Film);
        TEXTURE2D(_Surface);
        TEXTURE2D(_Zones);
        TEXTURE2D(_ForeheadMask);
        TEXTURE2D(_Micro); SAMPLER(sampler_Micro);
        TEXTURE2D(_MicroHeight);
        TEXTURE2D(_Edges);
        TEXTURE2D(_Macro);
        TEXTURE2D(_Central);

        struct Input
        {
            float4 position : POSITION;
            float3 normal : NORMAL;
            float4 tangent : TANGENT;
            float2 uv : TEXCOORD0;
            float4 profile : TEXCOORD1;
            half4 tint : TEXCOORD2;
            half4 finish : TEXCOORD3;
            float3 restNormal : TEXCOORD4;
            half4 color : COLOR;
        };
        struct Varyings
        {
            float4 clipPos : SV_POSITION;
            float3 world : TEXCOORD0;
            float3 normal : TEXCOORD1;
            float4 tangent : TEXCOORD2;
            float3 uv : TEXCOORD3; // UV0 plus soft forehead coverage
            half4 effect : TEXCOORD4;
            half4 visibility : TEXCOORD5;
            half4 tint : TEXCOORD6;
            float4 rest : TEXCOORD7;
        };

        // Filter only the optical transition on the single forehead chart.
        // At this part of the rest atlas 0.0035 UV is about one millimetre.
        float ForeheadCoverage(float2 uv)
        {
            float2 d = float2(.0035,0);
            float center = SAMPLE_TEXTURE2D_LOD(_ForeheadMask,sampler_LinearClamp,uv,0).r;
            float sides = SAMPLE_TEXTURE2D_LOD(_ForeheadMask,sampler_LinearClamp,uv+d,0).r
                        + SAMPLE_TEXTURE2D_LOD(_ForeheadMask,sampler_LinearClamp,uv-d,0).r
                        + SAMPLE_TEXTURE2D_LOD(_ForeheadMask,sampler_LinearClamp,uv+d.yx,0).r
                        + SAMPLE_TEXTURE2D_LOD(_ForeheadMask,sampler_LinearClamp,uv-d.yx,0).r;
            return .6*center + .1*sides;
        }

        Varyings Vert(Input v)
        {
            Varyings o;
            float3 position = v.position.xyz;
            float4 effect;
            // F3 keeps the undeformed receiving surface in UV1 and UV4.
            // Empty ToolsV2 uses the original vertex and has no site data.
            float3 axis = _Part > 6.5 ? v.restNormal : v.normal;
            o.rest = float4(_Part > 6.5 ? v.profile.xyz : position,dot(axis,_VacuumAxis.xyz));
            if (_Diagnostic < 0 && _Part < 5.5) v.profile = 0;
            if (_Part > 5.5)
                SitePose(position,v.normal,v.profile,v.tangent.xyz,v.restNormal,v.finish,effect);
            else
                Deform(position,v.normal,v.tangent,v.profile,effect);
            o.world = TransformObjectToWorld(position);
            o.clipPos = TransformWorldToHClip(o.world);
            o.normal = TransformObjectToWorldNormal(v.normal);
            o.tangent = float4(TransformObjectToWorldDir(v.tangent.xyz,false),v.tangent.w*GetOddNegativeScale());
            o.uv = float3(v.uv,0);
            UNITY_BRANCH if (_ForeheadEnabled > .5 && o.rest.y > .043 && (_Part < .5 || _Part > 6.5))
                o.uv.z = ForeheadCoverage(v.uv);
            o.effect = effect;
            o.visibility = v.color;
            o.tint = v.tint;
            return o;
        }

        float Window(float2 p, float k)
        {
            float2 edge = min(p,1-p);
            return saturate(k*min(edge.x,edge.y));
        }

        // Central differences in physical height per unit of *atlas* UV.
        // Gradients are taken before branching and scaled into each local window.
        float2 Relief(TEXTURE2D_PARAM(tex,smp),float2 p,float2 size,float2 scale,float2 dx,float2 dy)
        {
            float2 sx = dx*scale, sy = dy*scale;
            float radius = max(.72, .5*max(length(sx*size),length(sy*size)));
            float2 delta = radius/size;
            float xp = SAMPLE_TEXTURE2D_GRAD(tex,smp,p+float2(delta.x,0),sx,sy).r;
            float xm = SAMPLE_TEXTURE2D_GRAD(tex,smp,p-float2(delta.x,0),sx,sy).r;
            float yp = SAMPLE_TEXTURE2D_GRAD(tex,smp,p+float2(0,delta.y),sx,sy).r;
            float ym = SAMPLE_TEXTURE2D_GRAD(tex,smp,p-float2(0,delta.y),sx,sy).r;
            return float2(xp-xm,yp-ym)*(.8*.82)*scale/(2*delta);
        }

        float2 Gradient(float2 uv,float2 dx,float2 dy)
        {
            float side = uv.x > .38 ? 1 : 0;
            float2 edge = (uv-float2(.06+.56*side,.28))/float2(.07,.28);
            float2 mid = (uv-float2(.10,.28))/float2(.56,.28);
            float2 tip = (uv-float2(.30,.375))/.15;
            float e = Window(edge,16), m = Window(mid,24), c = Window(tip,12);
            float2 g = 0;
            UNITY_BRANCH if (_Reference > .5 || (e<1 && m<1 && c<1))
                g = Relief(TEXTURE2D_ARGS(_MicroHeight,sampler_Albedo),uv,4096,1,dx,dy);
            UNITY_BRANCH if (_Reference > .5 || (e>0 && m<1 && c<1))
                g = lerp(g, Relief(TEXTURE2D_ARGS(_Edges,sampler_Albedo),
                    float2((edge.x+side)*.5,edge.y),float2(2048,4096),1/float2(.14,.28),dx,dy),e);
            UNITY_BRANCH if (_Reference > .5 || (m>0 && c<1))
                g = lerp(g, Relief(TEXTURE2D_ARGS(_Macro,sampler_Albedo),mid,float2(8192,4096),1/float2(.56,.28),dx,dy),m);
            UNITY_BRANCH if (_Reference > .5 || c>0)
                g = lerp(g, Relief(TEXTURE2D_ARGS(_Central,sampler_Albedo),tip,4096,1/.15,dx,dy),c);
            return g;
        }

        float Spec(float3 n,float3 v,float3 l,float power)
        {
            return pow(saturate(dot(n,normalize(v+l))),power);
        }

        // Body-only coordinates move with the grain. Use the existing mipmapped
        // height tile at two scales, sampled along and across the keratin.
        float Keratin(Varyings i, inout float3 n, inout float3 pigment, inout float gloss)
        {
            float3 p = i.tint.xyz;
            bool sheet = i.tint.w > 9;
            bool fan = !sheet && i.tint.w > 7;
            float2 strip = sheet ? i.uv.xy * float2(1.3,.24) :
                float2(p.x+.44*p.y, p.z+.32*p.y);
            float2 cut = sheet ? strip.yx :
                float2(p.y-.38*p.x, p.x+.57*p.z);
            float2 uv = strip * (fan ? float2(.65,.086) : float2(.24,.17)) + float2(.72,.49);
            float a = SAMPLE_TEXTURE2D(_Micro,sampler_Micro,uv).r-.56;
            float b = SAMPLE_TEXTURE2D(_Micro,sampler_Micro,cut*.11+float2(.26,.64)).r-.56;
            float3 dx = ddx(i.world)*1000, dy = ddy(i.world)*1000;
            float3 sx = cross(dy,n), sy = cross(n,dx);
            float det = dot(dx,sx);
            float grain = a+.52*b;
            float fibres = fan ? smoothstep(.105,.14,pigment.r) : 1;
            float relief = sheet ? .006 : fan ? .004 : .013;
            float3 slope = (ddx(grain)*sx + ddy(grain)*sy) * sign(det) / max(1e-10,abs(det));
            n = normalize(n - slope * (relief*fibres));
            pigment *= max(.65, 1 + fibres*(.50*a+.76*b));
            gloss *= saturate(.92+.84*grain);
            if (!sheet) return 1;
            // Keep the dry, lifting fold milky. The pigment of the receiving
            // skin is visible through the more tightly adhered, thinner edges.
            float thin = smoothstep(.62,1,abs(i.uv.y));
            float lifted = smoothstep(.53,.86,i.visibility.g);
            float alpha = .24+.48*lifted+.69*grain-.15*thin;
            return clamp(alpha,.095,.85);
        }

        // Shallow, interrupted folds across the frontalis. The three valleys
        // are authored in head mm, not repeated in UV space. A low frequency
        // sample of the existing grain modulates both depth and oil.
        float3 Forehead(float2 p, float coverage, inout float3 n)
        {
            float weight = smoothstep(.40,1,coverage);
            float grain = SAMPLE_TEXTURE2D_LOD(_Micro,sampler_Micro,p*.009+float2(.51,-.08),3).r;
            float oil = clamp((grain-.564)*15,-1,1);
            float3 x = p.x - float3(-3.7,2.1,-.8);
            float3 freq = float3(.39,.27,.54);
            float3 wave, slope;
            sincos(x*freq,wave,slope);
            float3 bend = float3(.0031,.0024,.0036);
            float3 width = float3(.15,.21,.17);
            float3 q = (p.y-float3(64.4,69.6,75.2) + bend*x*x + .13*wave)/width;
            float3 spread = x/float3(14,22,17);
            float3 profile = exp(-q*q-spread*spread) * weight;
            float3 depth = profile * saturate(.72+.23*oil + .38*sin(x*float3(.56,.77,.31)));
            float3 dy = 2*q*depth*float3(.014,.023,.016)/width;
            float2 gradient = float2(dot(dy,2*bend*x+.13*freq*slope),dy.x+dy.y+dy.z);
            float3 tilt = TransformObjectToWorldDir(float3(gradient,0),false);
            n = normalize(n - tilt + dot(n,tilt)*n);
            // Soft occlusion follows each valley even where the oil breaks up
            // its highlight. Keep it separate from the measured tool shadow.
            float occlusion = dot(lerp(profile,depth,.39),float3(.11,.13,.115));
            return float3(oil*weight,depth.x+depth.y+depth.z,occlusion);
        }

        float3 ContactNormal(Varyings i, out float shadow, out float3 finish)
        {
            float3 n = normalize(i.normal);
            shadow = i.effect.w;
            finish = 0;
            UNITY_BRANCH if (VacuumActive() && (_Part < .5 || _Part > 6.5))
            {
                // The rest mesh is coarser than the 0.36 mm imprint. Evaluate
                // the same field here so an open arc cannot inherit shadow
                // from the two supported vertices of a spanning triangle.
                float3 tilt;
                float shade;
                VacuumPressure(i.rest.xyz,i.rest.w,tilt,shade);
                tilt = TransformObjectToWorldDir(tilt,false);
                n = normalize(n + tilt - dot(n,tilt)*n);
                shadow = ContactShadow(shade,shadow);
            }
            UNITY_BRANCH if (i.uv.z > .40)
                finish = Forehead(i.rest.xy*1000,i.uv.z,n);
            return n;
        }

        half4 Shade(Varyings i) : SV_Target
        {
            bool layer = _Part > 6.5;
            float shadow;
            float3 finish;
            float3 n = ContactNormal(i,shadow,finish);
            float3 v = GetWorldSpaceNormalizeViewDir(i.world);
            float3 key = normalize(float3(-82,105,-70)-i.world*1000);
            float3 fill = normalize(float3(102,50,-70)-i.world*1000);
            float3 rim = normalize(float3(70,80,32)-i.world*1000);
            if ((_Part > 5.5 || VacuumActive() || _ForeheadEnabled > .5) && (_Diagnostic == 12 || _Diagnostic == 13))
            {
                float3 l = _Diagnostic == 12 ? key : normalize(float3(82,105,-70)-i.world*1000);
                float grey = .40*(.28+.90*saturate(.15+.85*dot(n,l)))+.10*Spec(n,v,l,32);
                return half4((grey*(1-shadow)).xxx,1);
            }
            if (_Part > 5.5 && !layer)
            {
                // Body colour and gloss travel with the actual vertices. No
                // face UVs or baked skin highlights follow an extracted part.
                float3 base = i.visibility.rgb;
                float gloss = i.visibility.a;
                float alpha = 1;
                UNITY_BRANCH if (i.tint.w > 5.5) alpha = Keratin(i,n,base,gloss);
                float light = .31 + .92*saturate(dot(n,key)) + .38*saturate(dot(n,fill))
                    + .28*saturate(dot(n,rim));
                // The thin flake also transmits diffuse light from its reverse side.
                if (i.tint.w > 9.5)
                    light += .50*saturate(-dot(n,key)) + .18*saturate(-dot(n,fill));
                float spec = gloss*(.17*Spec(n,v,key,28) + .21*Spec(n,v,key,94)
                    + .14*Spec(n,v,rim,48) + .085*Spec(n,v,fill,32));
                float3 body = (base*light + spec)*(1-shadow);
                if (_Diagnostic==1) body = .5*n+.5;
                if (_Diagnostic==9) body = base;
                return half4(body,alpha);
            }
            float2 uv = i.uv.xy;
            float3 albedo = SAMPLE_TEXTURE2D(_Albedo,sampler_Albedo,uv).rgb;
            float3 map = UnpackNormal(SAMPLE_TEXTURE2D(_Normal,sampler_Albedo,uv));
            float3 s = SAMPLE_TEXTURE2D(_Surface,sampler_Albedo,uv).rgb;
            float4 film = SAMPLE_TEXTURE2D(_Film,sampler_Albedo,uv);
            float3 zone = SAMPLE_TEXTURE2D(_Zones,sampler_Albedo,uv).rgb;
            // Preserve the baked attenuation in the pores. Rougher valleys
            // break the narrow reflection more strongly than the broad one.
            film.r *= 1 + .14*finish.x - .10*finish.y;
            film.g *= 1 + .48*finish.x - .36*finish.y;
            film.b += .05*finish.y - .035*finish.x;
            if (layer)
            {
                // Linear skin-space channels. A pure pigment change leaves
                // normals, film, scatter and both highlights entirely intact.
                albedo *= 1 - i.tint.x*float3(.27,.34,.30);
                albedo *= 1 + i.tint.y*float3(.052,-.30,-.24);
                albedo *= 1 - i.tint.z*float3(.54,.42,.29)*(.64+.36*saturate(dot(n,v)));
                albedo = lerp(albedo, float3(.92,.77,.54), i.tint.w);
                albedo = lerp(albedo, float3(.40,.134,.074), i.effect.x);
                film.g *= 1-i.effect.z;
            }
            float3 t = normalize(i.tangent.xyz-dot(i.tangent.xyz,n)*n);
            float3 b = cross(n,t)*i.tangent.w;
            float2 dx = ddx(uv), dy = ddy(uv);
            float3 px = ddx(i.world)*1000, py = ddy(i.world)*1000;
            float2 g = Gradient(uv,dx,dy);
            float3 rx = cross(py,n), ry = cross(n,px);
            float det = dot(px,rx);
            float3 slope = (dot(g,dx)*rx+dot(g,dy)*ry)*sign(det)/max(abs(det),1e-10);
            float detail = layer ? 1-saturate(i.effect.y) : 1-smoothstep(0,.075,i.effect.y);
            float3 sculpt = normalize(n*map.z+t*map.x+b*map.y);
            float3 fine = normalize(lerp(n,sculpt-slope,detail));
            float3 low = normalize(float3(0,-65,-66)-i.world*1000);
            float4 vis = i.visibility;
            float scatter = saturate(film.a*1.35+.15*zone.g);
            float side = smoothstep(.60,.97,abs(n.x));
            float keySide = smoothstep(-.4,.4,n.x);
            float3 soft = normalize(lerp(n,fine,.74-.15*scatter+.26*side+.14*keySide));
            float wrap = .06+.105*scatter;
            float4 lambert = saturate(wrap+(1-wrap)*float4(dot(soft,key),dot(soft,fill),dot(soft,rim),dot(soft,low)));
            // The broad fill and rim are much closer to the left cheek.
            float3 mm = i.world * 1000;
            float lateral = smoothstep(0,55,mm.x);
            float light = .20 + dot(lambert*vis,float4(1.14,.42+.33*lateral,.66+.53*lateral,.16));
            light += .10*side + .12*lateral;
            // Fill light scattered through the nasal wing and adjacent fold.
            light += .14*zone.b*saturate(dot(n,fill))*vis.g;
            float ao = lerp(1,s.r,.25);
            ao *= 1 - finish.z*detail;
            float3 diffuse = albedo*light*float3(.94,1.085,1.225)*ao;
            diffuse *= lerp(float3(1,.82,.77),1,smoothstep(.15,.83,light));
            diffuse *= 1 + .09*(s.b-.5)*scatter;
            float flush = layer ? 0 : i.effect.x*(1-smoothstep(.65,1.96,i.effect.z));
            diffuse *= lerp(1,float3(.96,.61,.53),flush);
            float power = lerp(36,9,s.g);
            float broad = .139*film.r*(vis.r*Spec(fine,v,key,power)
                + .47*vis.g*Spec(fine,v,fill,power)+.53*vis.b*Spec(fine,v,rim,power));
            float coat = film.g*(.54+.38*zone.b)*(vis.r*Spec(fine,v,key,lerp(108,35,film.b))
                + .54*vis.g*Spec(fine,v,fill,lerp(146,32,film.b)));
            float3 color = (diffuse+(broad+coat)*detail)*(1-shadow);
            float3 wall = float3(.44,.135,.078)*(.75+.25*light)/(1+i.effect.y*1.32);
            // Use the interpolated radius at the mouth, so a partially
            // submerged facet cannot draw a dark triangle above the lip.
            float opening = i.effect.x*(1-smoothstep(.89,1.08,i.effect.z));
            float depth = smoothstep(0,.32,i.effect.y)*(1-smoothstep(.91,1.01,i.effect.z));
            if (!layer) color = lerp(color,wall,max(opening,depth));
            if (_Diagnostic==1) color = fine*.5+.5;
            if (_Diagnostic==2) color = s.rrr;
            if (_Diagnostic==3) color = vis.rgb;
            if (_Diagnostic==4) color = broad*4;
            if (_Diagnostic==5) color = coat*4;
            if (_Diagnostic==6) color = .4+2*slope;
            if (_Diagnostic==7) color = zone;
            if (_Diagnostic==8) color = float3(i.effect.y,shadow,i.effect.x);
            if (_Diagnostic==9) color = albedo;
            if (_Diagnostic==10) color = film.rgb;
            if (_Diagnostic==11) color = s;
            return half4(color,1);
        }

        float3 _LightDirection;
        float4 Shadow(Input v) : SV_POSITION
        {
            Varyings o = Vert(v);
            return ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(o.world,o.normal,_LightDirection)));
        }
        half4 Depth() : SV_Target { return 0; }
        half4 Normals(Varyings i) : SV_Target
        {
            float shadow;
            float3 finish;
            return half4(ContactNormal(i,shadow,finish),0);
        }
        ENDHLSL

        Pass
        {
            Name "Forward"
            Blend [_PartSrcBlend] [_PartDstBlend], One OneMinusSrcAlpha
            ZWrite [_PartZWrite]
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
