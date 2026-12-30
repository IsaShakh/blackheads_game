#ifndef BLACKHEADS_CONTACT_INCLUDED
#define BLACKHEADS_CONTACT_INCLUDED
#include "PlugShadow.hlsl"

// All three parts are in the same head-local space. Geometry uses metres,
// while the curve parameters below are in the artist's millimetres.
CBUFFER_START(UnityPerMaterial)
    float4 _Contact; // xyz centre, w indentation shared by skin, plug and wire
    float4 _Axis;    // xyz normal, w wire present
    float4 _Blade;   // xyz edge centre, w load
    float4 _Across;  // xyz along the working edge, w supported
    float4 _Travel;  // xyz forward tangent, w cheek softness
    float4 _Vacuum;        // xyz centre, w smoothed lift in metres (already weighted by suction)
    float4 _VacuumAxis;    // xyz normal, w contact of the rigid rim
    float4 _VacuumTangent; // xyz sample zero, w exact 24-bit support mask
    float4 _VacuumRoot; // rigid 01/09 body, head-local rest anchor + enabled
    float4 _JawLeft, _JawRight; // inner pad centres, local metres; w marks visible steel
    float4 _PadA, _PadB; // centres in m, w = visual compression
    float4 _PadMid, _PadAxis, _PadNormal; // w = crest height, shift and half-width in mm
    float4 _PadLight; // two shadow weights and active flag
    float4 _StripCenter, _StripAxis, _StripNormal;
    float4 _StripRows; // longitudinal front (m) and tension for each row
    float4 _Tray[9]; // contact ellipses of the first layer, in tray mm
    float4 _Shapes[3]; // opening, recovery, depth (mm), radius (mm)
    float4 _PoreNormals[3]; // normal, Blender phase
    float _DenseSkin, _First;
    float _Part;     // legacy 0..5, site-local body 6, render skin / fibres 7
    float _Feather, _Diagnostic, _Reference, _ForeheadEnabled;
    float4 _Tissue;  // head-local centre and soft occlusion on the display skin
    float4 _Feet[3], _Caps[3];
    float _SkinOil, _SkinTone;
    float2 _DomeScale; // approved radial and axial dimensions relative to F3
CBUFFER_END

TEXTURE2D(_Dense);
float4 Row(int column, int slot) { return LOAD_TEXTURE2D(_Dense,int2(column,slot)); }

// Project each tapered tip onto the local patch along the portrait key.
float TipShade(float3 rest, float3 normal, float3 pad, float3 light)
{
    float3 delta = 1000*(pad-rest);
    float h = dot(delta,normal);
    float reach = clamp(h,0,3);
    float3 shadow = delta - light*reach/max(.38,dot(light,normal));
    float radius = .072 + reach*.15;
    float w = saturate(1-dot(shadow,shadow)/(radius*radius));
    return .56*w*w*saturate(1+h*16)/(1+reach*1.6);
}

float Bell(float x) { return exp(-x * x); }

// Inner wall curve from pores.py. Cubic segments preserve the rounded root
// and the steep part just inside the lip. Return height and slope together.
float2 Curve(float r, float a, float b, float ha, float hb, float da, float db)
{
    float t = saturate((r - a) / (b - a));
    float c = (hb - ha) / (b - a);
    float s = da + db - 2 * c, q = 3 * c - 2 * da - db;
    return float2(ha + (b-a)*t*(da+t*(q+t*s)), da+t*(2*q+3*t*s));
}

float2 Wall(float r)
{
    if (r >= 1) return 0;
    if (r < .32) return Curve(r, 0,.32, 1,.922, 0,-.52);
    if (r < .665) return Curve(r, .32,.665, .922,.675, -.52,-.76);
    if (r < .76) return Curve(r, .665,.76, .675,.60, -.76,-1.03);
    if (r < .837) return Curve(r, .76,.837, .60,.48, -1.03,-2.36);
    if (r < .935) return Curve(r, .837,.935, .48,.145, -2.36,-3.35);
    if (r < .983) return Curve(r, .935,.983, .145,.022, -3.35,-1.85);
    return Curve(r, .983,1, .022,0, -1.85,0);
}

// Height and its two slopes in the tangent frame of the working edge.
// The same profile seats the bevel, pushes up the leading fold and moves
// the resting wax and hair. Positive depression goes into the skin.
float BladePressure(float3 p, float3 n, out float3 tilt, out float shade)
{
    float3 d = (p-_Blade.xyz)*1000;
    tilt = 0;
    shade = 0;
    float r2 = dot(d,d);
    if (r2 >= 12) return 0;
    float x = dot(d,_Travel.xyz), y = dot(d,_Across.xyz);
    float3 normal = cross(_Across.xyz,_Travel.xyz);
    float weight = smoothstep(.3,.74,dot(n,normal))*(1-smoothstep(8,12,r2));
    float side = saturate((abs(y)-1.12)/.86);
    float envelope = 1-side*side*(3-2*side);
    float taper = -sign(y)*6*side*(1-side)/.86;
    float width = .51+.13*_Travel.w;
    float crest = (x-.84-.13*_Travel.w)/width;
    float fold = .34*Bell(crest);
    float groove = .105*Bell(x/.43);
    float height = groove-fold;
    float slope = 2*(fold*crest/width-groove*x/(.43*.43));
    tilt = weight*_Blade.w*(slope*envelope*_Travel.xyz+height*taper*_Across.xyz);
    shade = weight*envelope*(.52*Bell(x/.23)+.26*Bell((x+.48)/.78)
        + _Blade.w*(.14*Bell((crest-1.18)/.57)-.075*Bell(crest/.58)));
    return weight*_Blade.w*envelope*height;
}

float LoopPressure(float3 p, float3 n, out float3 tilt, out float shade)
{
    float3 d = (p - _Contact.xyz) * 1000;
    tilt = 0;
    shade = 0;
    float distance2 = dot(d,d);
    float facing = dot(n,_Axis.xyz);
    if (distance2 >= 16 || (_Feather < .5 && facing < .7)) return 0;
    // Keep full pressure at every valid rim sample. Ease away across
    // adjacent facets and at the spherical limit on curved surfaces.
    float weight = _Feather > .5 ? smoothstep(.22,.7,facing)
        * (1-smoothstep(10.24,16,distance2)) : 1;
    d -= dot(d,_Axis.xyz) * _Axis.xyz;
    float r = length(d);
    float x = (r - 2.12) / .91;
    float envelope = smoothstep(.85,1.50,r) * (1-smoothstep(3.35,4,r));
    float depression = .32 * _Contact.w * Bell(x) * envelope;
    float h = saturate((r-.85)/.65), k = saturate((r-3.35)/.65);
    float slope = .32*_Contact.w*Bell(x)*(6*(h*(1-h)-k*(1-k))/.65 - 2*x*envelope/.91);
    tilt = slope * d / max(r,.001);
    shade = _Axis.w * (.52 * Bell((r-2.12)/.19) + .13 * Bell(x*2));
    tilt *= weight;
    shade *= weight;
    return depression * weight;
}

bool VacuumActive() { return _Vacuum.w > 0 || _VacuumAxis.w > 0; }

// Between samples i and i+1, return the contact weight and its derivative
// per radian. Wrap at sample zero even when atan2 rounds up to a full turn.
float2 RimSupport(float3 d)
{
    uint mask = (uint)_VacuumTangent.w;
    if (mask == 0xffffffu) return float2(1,0);
    float3 x = _VacuumTangent.xyz, y = cross(_VacuumAxis.xyz,x);
    float sector = frac(atan2(dot(d,y),dot(d,x)) / TWO_PI) * 24;
    uint i = (uint)sector % 24u;
    float a = (mask >> i) & 1u, b = (mask >> ((i+1u) % 24u)) & 1u;
    float t = frac(sector);
    return float2(lerp(a,b,t*t*(3-2*t)), (b-a)*6*t*(1-t)*(24/TWO_PI));
}

// Signed depression (mm), derivatives in the head frame, and rim shadow.
// The validated disk bounds the field. Fall off before its 3.40 mm edge,
// across a leak, and away from the visible side of a fold.
float VacuumPressure(float3 p, float facing, out float3 tilt, out float shade)
{
    tilt = 0;
    shade = 0;
    float3 axis = _VacuumAxis.xyz;
    float3 d = (p-_Vacuum.xyz)*1000;
    float z = dot(d,axis);
    d -= z*axis;
    float r2 = dot(d,d);
    if (r2 >= 3.36*3.36 || abs(z) >= 1.15 || facing <= .45) return 0;

    float r = sqrt(r2);
    float2 m = float2(1,0);
    if (r > .85) m = RimSupport(d);
    float t = saturate((r-.85)/1.85);
    float vent = t*t*(3-2*t);
    float seal = 1-(1-m.x)*vent;
    float dome = max(0,1-r2/9);
    float x = (r-3)/.36;
    float rim = max(0,1-x*x);
    float h = 1000*_Vacuum.w, b = .045*_VacuumAxis.w;
    float depression = b*m.x*rim*rim - h*seal*dome*dome;
    float gate = smoothstep(.45,.70,facing)*(1-smoothstep(.65,1.15,abs(z)));
    shade = .42*gate*_VacuumAxis.w*m.x*rim*rim;

    float radial = h*dome*(4*r*seal/9 + dome*(1-m.x)*6*t*(1-t)/1.85)
                 - b*m.x*4*x*rim/.36;
    float angular = (b*rim*rim - h*dome*dome*vent)*m.y;
    float3 ray = d/max(r,.001);
    tilt = gate*(radial*ray + angular*cross(axis,ray)/max(r,.85));
    return gate*depression;
}

// Head-local metres in, tangent-plane millimetres below. The row fronts
// come from T7. No movement, timing or contact decisions are made here.
float StripPressure(float3 rest, out float3 tilt, out float shade)
{
    tilt = 0;
    shade = 0;
    float3 d = 1000*(rest-_StripCenter.xyz);
    float3 across = cross(_StripNormal.xyz,_StripAxis.xyz);
    float u = dot(d,_StripAxis.xyz)+6;
    float v = dot(d,across);
    float depth = abs(dot(d,_StripNormal.xyz));
    if (depth > 3 || abs(v) > 3.5 || u < -2.5 || u > 26) return 0;
    float side = saturate(.5+.25*v);
    float2 state = lerp(_StripRows.xz,_StripRows.yw,side);
    float front = 1000*state.x;
    float s = u-front;
    float edge = 1-smoothstep(1.82,2.1,abs(v));
    float mask = edge*(1-smoothstep(2.4,3,depth));
    float width = .34;
    float lift = .025*state.y*Bell((s+.21)/width);
    float seat = .012*smoothstep(-.18,.18,s)*(1-smoothstep(11.84,12,u));
    float grad = 2*lift*(s+.21)/(width*width);
    float skew = (_StripRows.y-_StripRows.x)*250;
    tilt = mask*grad*(_StripAxis.xyz-skew*across);

    // One shadow, widest at the free end. Fade the stationary contact
    // towards the far edge and feather the silhouette across both rows.
    float fold = smoothstep(0,.65,front);
    float rim = .42*fold*Bell((s+.48)/.25);
    float spread = .23+.46*saturate(s/5);
    float loose = smoothstep(-spread,spread,s)*(1-smoothstep(front+1,front+2.35,s));
    float penumbra = (1-smoothstep(1.89,2+spread,abs(v-.19)))*loose;
    shade = (1-smoothstep(2.4,3,depth))*max(edge*rim,.23*fold*penumbra);
    return mask*(seat-lift);
}

// Elliptical compact support with a zero slope on the boundary. The
// gradient of signed pressure tilts the normal of the displaced surface.
float FingerBell(float2 xy, float2 radii, float strength, inout float2 slope)
{
    float2 g = xy/(radii*radii);
    float k = saturate(1-dot(xy,g));
    slope -= 4*strength*k*g;
    return strength*k*k;
}

float FingerPressure(float3 rest, out float3 tilt, out float shade)
{
    float3 d = (rest-_PadMid.xyz)*1000;
    float3 x = _PadAxis.xyz;
    float3 y = cross(_PadNormal.xyz,x);
    float2 mid = float2(dot(d,x),dot(d,y));
    float3 da = (rest-_PadA.xyz)*1000;
    float3 db = (rest-_PadB.xyz)*1000;
    float2 a = float2(dot(da,x),dot(da,y));
    float2 b = float2(dot(db,x),dot(db,y));
    float2 slope = 0;
    float2 size = float2(1.55,1.27), expand = float2(.65,.51);
    float pressure = FingerBell(a,size+expand*_PadA.w,.39*_PadA.w,slope);
    pressure += FingerBell(b,size+expand*_PadB.w,.39*_PadB.w,slope);
    pressure += FingerBell(mid-float2(_PadAxis.w,0),float2(_PadNormal.w,2.7),-_PadMid.w,slope);
    float front = 1-smoothstep(2,4,abs(dot(d,_PadNormal.xyz)));
    tilt = front*(x*slope.x+y*slope.y);
    // Warm contact core and wider penumbra, independently on each side.
    a /= float2(2.48,2.52);
    b /= float2(2.48,2.52);
    float2 r = float2(dot(a,a),dot(b,b));
    float2 shadow = (.53*exp2(-.99*r)+.24*(1-smoothstep(.36,1.25,r)))*_PadLight.xy;
    shade = front*(1-(1-shadow.x)*(1-shadow.y));
    return front*pressure;
}

float PressureAt(float3 p, float3 n, out float3 tilt, out float shade, bool skin = false)
{
    float pressure;
    UNITY_BRANCH if (VacuumActive())
    {
        pressure = VacuumPressure(p,dot(n,_VacuumAxis.xyz),tilt,shade);
        // Portrait resolves the narrow ring per pixel. Keep only the actual
        // displacement here, leaving the local pore relief and shadow intact.
        if (skin) { tilt = 0; shade = 0; }
    }
    else if (_PadLight.w > .5)
    {
        pressure = FingerPressure(p,tilt,shade);
        if (skin) { tilt = 0; shade = 0; }
    }
    else if (_StripCenter.w > .5)
    {
        pressure = StripPressure(p,tilt,shade);
        if (skin) { tilt = 0; shade = 0; }
    }
    else if (_Across.w > .5) pressure = BladePressure(p,n,tilt,shade);
    else pressure = LoopPressure(p,n,tilt,shade);
    return pressure;
}

// F3 receives the local relief on the CPU. Apply only the tool field at
// the corresponding rest sample, in head metres, never at the displaced point.
float ToolOffset(float3 rest, float3 axis, out float3 tilt, out float shadow, bool skin = false)
{
    return -.001 * PressureAt(rest, axis, tilt, shadow, skin);
}

void SitePose(inout float3 p, inout float3 n, float4 profile, float3 axis,
              float3 restNormal, float4 finish, out float4 effect)
{
    float3 tilt;
    float shade;
    effect = 0;
    if (_Part < 6.5)
    {
        // The Transform maps local +Z to the anchor normal. The same key
        // becomes a rigid carrier mesh by setting the pressure weight to zero.
        float3 rest = VacuumActive() && _VacuumRoot.w > .5 ? _VacuumRoot.xyz : profile.xyz;
        p.z += profile.w * ToolOffset(rest, axis, tilt, shade);
        effect = float4(0,0,0,profile.w*shade);
        return;
    }
    p += restNormal * ToolOffset(profile.xyz, restNormal, tilt, shade, true);
    n = normalize(n + tilt - dot(n,tilt)*n);
    effect = float4(finish.xy, finish.w, ContactShadow(shade, finish.z));
}

float3 Turn(float4 q, float3 p)
{
    return p + 2*cross(q.xyz,cross(q.xyz,p)+q.w*p);
}

void WaxPose(inout float3 p, inout float3 n, inout half4 pigment, float3 emerge, float3 seat,
             float3 lifted, int slot, out float4 effect)
{
    float4 centre = Row(0,slot), q = Row(1,slot), key = Row(4,slot);
    p = centre.xyz + Turn(q,(p + emerge*key.x + seat*key.y)*key.z);
    n = normalize(Turn(q,lerp(n,lifted,key.x)));
    float3 faceAxis = Row(3,slot).xyz;
    float3 radial = (p-centre.xyz)*1000;
    radial -= faceAxis*dot(radial,faceAxis);
    n = normalize(n+.52*radial*(1-smoothstep(0,.24,key.x))*(1-key.w));
    pigment.rgb *= centre.w;
    // Signed resting height for the soft transition into the lip. Fade
    // this contact term out once the shape key exposes the shaft.
    pigment.a = saturate(.5+dot(p-centre.xyz,Row(3,slot).xyz)*5300+key.x*3+key.w);
    effect = 0;
    if (key.w == 0 && _Axis.w + _Contact.w + _Across.w > 0)
    {
        float3 axis = Row(3,slot).xyz;
        // Project to the receiving plane, never press along the wax normal.
        float3 tilt;
        float shade;
        float3 at = p - axis*dot(p-centre.xyz,axis);
        p -= axis*(.001*PressureAt(at,axis,tilt,shade));
        n = normalize(n + tilt*dot(n,axis));
        pigment.rgb *= 1-.52*shade;
    }
}

// profile.xy = d(normalized elliptical radius)/d(local mm), z = radius, w = ID.
// For the wire, profile.xyz holds the contact sample under the cross section.
void Deform(inout float3 p, inout float3 n, float4 tangent, float4 profile, out float4 effect)
{
    bool wire = _Part > 1.5;
    if (_Part > .5 && !wire && _PoreNormals[clamp((int)profile.w-1,0,2)].w > .74)
    {
        effect = 0;
        return;
    }
    float3 axis = wire ? tangent.xyz : n;
    float3 tilt;
    float shade;
    float press = PressureAt(wire ? profile.xyz : p, axis, tilt, shade, _Part < .5);
    p -= axis * (press * .001);
    effect = float4(0,0,4,shade);
    if (_Part > .5) return;
    float3 offset = (p - _Tissue.xyz)*1000 + float3(-1,1,0);
    effect.w += _Tissue.w * (.35 * (1-smoothstep(4,16,length(offset)))
                            + .22 * (1-smoothstep(2,7,length(offset))));
    float occlusion = 0;
    if (_DenseSkin > .5)
    {
        if (profile.w > .5)
        {
            int slot = (int)profile.w-1;
            occlusion = PlugShadow(p,Row(5,slot),Row(6,slot));
        }
    }
    else
    {
        [unroll] for (int j=0; j<3; ++j)
            occlusion = max(occlusion,PlugShadow(p,_Feet[j],_Caps[j]));
    }
    effect.w += (1-effect.w)*occlusion;
    if (profile.w > .5)
    {
        int i = clamp((int)profile.w - 1, 0, 2);
        float4 shape = _Shapes[i];
        float3 z = _PoreNormals[i].xyz;
        float phase = _PoreNormals[i].w;
        if (_DenseSkin > .5)
        {
            int slot = (int)profile.w-1;
            shape = Row(2,slot);
            float4 axisPhase = Row(3,slot);
            z = axisPhase.xyz;
            phase = axisPhase.w;
        }
        float3 x = normalize(cross(z,float3(0,1,0)));
        float3 y = cross(x,z);
        float3 gradient = x * profile.x + y * profile.y;
        // Soft contact shadow opposite the key. It recedes as the root lifts.
        float exposed = smoothstep(.15,.64,phase) * (1-smoothstep(.74,.79,phase));
        float occluded = saturate(dot(gradient,float3(.65,-.76,0)) * shape.w);
        effect.w += exposed * (.08 + .32 * occluded) * Bell((profile.z-1.05)/.93);
        float scale = 1 - .52 * shape.y;
        float r = profile.z / scale;
        float2 wall = Wall(r) * shape.z;
        float width = .34 + .8 * shape.w;
        float dist = profile.z * .965 * shape.w;
        float hollow = .33*shape.w*Bell(dist/width)*shape.x*(1-.76*shape.y);
        float lip = (.018 + .022 * shape.x) * (1 - .82 * shape.y) * Bell((r-1.11)/.24);
        if (_DenseSkin > .5)
        {
            lip *= .64;
            // Keep the entire shoulder inside its own local opening.
            hollow *= 1-smoothstep(.97,1.42,r);
        }
        float relax = 1-smoothstep(.765,.831667,phase);
        hollow *= relax;
        lip *= relax;
        p -= z * ((wall.x + hollow - lip) * .001);
        // A very steep analytic wall has a near-horizontal normal at the
        // last interior sample. Taper only that normal across the shoulder,
        // keeping the actual displaced geometry and depth unchanged.
        if (_Feather > .5) wall.y *= 1-smoothstep(.78,.97,r);
        tilt += gradient * ((wall.y + 2*lip*(r-1.11)/(.24*.24)) / scale
            - 2 * hollow * dist * .965 * shape.w / (width * width));
        if (_DenseSkin > .5)
        {
            // A shallow, warm residual pit as the stretched wall contracts.
            float pit = .045 * shape.y * Bell(r/1.18);
            p -= z * (.001*pit);
            tilt -= gradient * (2*pit*r/(1.18*1.18*scale));
            effect.w += (1-effect.w)*(.28*shape.y*Bell(r/1.07) +
                .29*(1-shape.x)*Bell((r-.85)/.42));
        }
        effect.xyz = float3(shape.x * (1-shape.y), wall.x, r);
    }
    n = normalize(n + tilt - dot(n,tilt)*n);
}
#endif
