#ifndef BLACKHEADS_CONTACT_INCLUDED
#define BLACKHEADS_CONTACT_INCLUDED
#include "PlugShadow.hlsl"

// All three parts are in the same head-local space. Geometry uses metres,
// while the curve parameters below are in the artist's millimetres.
CBUFFER_START(UnityPerMaterial)
    float4 _Contact; // xyz centre, w indentation shared by skin, plug and wire
    float4 _Axis;    // xyz normal, w wire present
    float4 _Shapes[3]; // opening, recovery, depth (mm), radius (mm)
    float4 _PoreNormals[3]; // normal, Blender phase
    float _Part;     // skin, wax, steel
    float4 _Tissue;  // head-local centre and soft occlusion on the display skin
    float4 _Feet[3], _Caps[3];
CBUFFER_END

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

float PressureAt(float3 p, float3 n, out float3 tilt, out float shade)
{
    float3 d = (p - _Contact.xyz) * 1000;
    tilt = 0;
    shade = 0;
    if (dot(d,d) >= 16 || dot(n,_Axis.xyz) < .7) return 0;
    d -= dot(d,_Axis.xyz) * _Axis.xyz;
    float r = length(d);
    float x = (r - 2.12) / .91;
    float envelope = smoothstep(.85,1.50,r) * (1-smoothstep(3.35,4,r));
    float depression = .32 * _Contact.w * Bell(x) * envelope;
    float h = saturate((r-.85)/.65), k = saturate((r-3.35)/.65);
    float slope = .32*_Contact.w*Bell(x)*(6*(h*(1-h)-k*(1-k))/.65 - 2*x*envelope/.91);
    tilt = slope * d / max(r,.001);
    shade = _Axis.w * (.52 * Bell((r-2.12)/.19) + .13 * Bell(x*2));
    return depression;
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
    float press = PressureAt(wire ? profile.xyz : p, axis, tilt, shade);
    p -= axis * (press * .001);
    effect = float4(0,0,4,shade);
    if (_Part > .5) return;
    float3 offset = (p - _Tissue.xyz)*1000 + float3(-1,1,0);
    effect.w += _Tissue.w * (.35 * (1-smoothstep(4,16,length(offset)))
                            + .22 * (1-smoothstep(2,7,length(offset))));
    float occlusion = 0;
    [unroll] for (int j=0; j<3; ++j)
        occlusion = max(occlusion,PlugShadow(p,_Feet[j],_Caps[j]));
    effect.w += (1-effect.w)*occlusion;
    if (profile.w > .5)
    {
        int i = clamp((int)profile.w - 1, 0, 2);
        float4 shape = _Shapes[i];
        float3 z = _PoreNormals[i].xyz;
        float3 x = normalize(cross(z,float3(0,1,0)));
        float3 y = cross(x,z);
        float3 gradient = x * profile.x + y * profile.y;
        // Soft contact shadow opposite the key. It recedes as the root lifts.
        float phase = _PoreNormals[i].w;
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
        float relax = 1-smoothstep(.765,.831667,phase);
        hollow *= relax;
        lip *= relax;
        p -= z * ((wall.x + hollow - lip) * .001);
        tilt += gradient * ((wall.y + 2*lip*(r-1.11)/(.24*.24)) / scale
            - 2 * hollow * dist * .965 * shape.w / (width * width));
        effect.xyz = float3(shape.x * (1-shape.y), wall.x, r);
    }
    n = normalize(n + tilt - dot(n,tilt)*n);
}
#endif
