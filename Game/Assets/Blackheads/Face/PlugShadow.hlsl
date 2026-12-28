#ifndef BLACKHEADS_PLUG_SHADOW
#define BLACKHEADS_PLUG_SHADOW
// Local masks describe the visible part only. Combine with the tool's
// occlusion once, so an absent body leaves no second shadow at its origin.
float ContactShadow(float tool, float local)
{
    return 1 - (1 - saturate(tool)) * (1 - saturate(local));
}

// Local occlusion from the taper and the broad end. Evaluate on receiver
// vertices, including the refined skin and the deforming working ply.
float PlugShadow(float3 p, float4 foot, float4 cap)
{
    if (foot.w <= 0) return 0;
    float3 d = (p-foot.xyz)*1000;
    if (dot(d,d) > 20) return 0;
    float3 segment = (cap.xyz-foot.xyz)*1000;
    float t = saturate(dot(d,segment)/max(dot(segment,segment),.001));
    d -= t*segment;
    float r = cap.w*lerp(.92,1.34,t);
    float u = dot(d,d)/(r*r);
    return foot.w*(.56*exp(-1.2*u)+.25*exp(-.32*u));
}
#endif
