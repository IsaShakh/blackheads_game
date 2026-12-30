Shader "Blackheads/Vellus"
{
    Properties
    {
        [HideInInspector] _SkinOil("Skin oil",Range(0,1)) = .5
        [HideInInspector] _SkinTone("Skin tone",Range(0,1)) = .5
        [HideInInspector] _Feather("Face contact", Float) = 1
        [HideInInspector] _Part("Geometry", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "Fibre"
            Cull Off
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Strand
            #pragma fragment Shade
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "../Contact.hlsl"

            struct Line
            {
                float4 clipPos : SV_POSITION;
                float3 ribbon : TEXCOORD0;
                float glint : TEXCOORD1;
            };
            Line Strand(float3 p:POSITION,float3 along:NORMAL,float2 uv:TEXCOORD0,
                        float3 axis:TEXCOORD1,float3 root:TEXCOORD2)
            {
                float3 tilt;
                float shade;
                // F3 stores a common rest root on the three pairs of a strip.
                // It follows the same tool indentation without stretching.
                p += axis*ToolOffset(_Part > 6.5 ? root : p,axis,tilt,shade);
                float3 w = TransformObjectToWorld(p);
                float3 v = GetWorldSpaceNormalizeViewDir(w);
                float3 t = TransformObjectToWorldDir(along);
                float3 lateral = SafeNormalize(cross(v,t));
                float4 clip = TransformWorldToHClip(w);
                float pixel = 2*abs(clip.w/UNITY_MATRIX_P._m11)/_ScaledScreenParams.y;
                float width = abs(uv.x)/pixel;
                Line o;
                o.clipPos = TransformWorldToHClip(w+lateral*sign(uv.x)*pixel*(width+.65));
                o.ribbon = float3(sign(uv.x)*(width+.65),width,(1-shade)*uv.y);
                // Skin bounce and surface sheen only. Keep the fibre pigment,
                // width, coverage and its contact shadow independent of tone.
                float bounce = .24+.09*(.5-_SkinTone);
                float shine = .45+.075*(_SkinOil-.5);
                o.glint = bounce+shine*pow(saturate(1-abs(dot(t,normalize(v+normalize(float3(-.6,.7,-.5)))))),4);
                return o;
            }
            half4 Shade(Line i) : SV_Target
            {
                float radius = i.ribbon.y;
                float coverage = saturate(radius+.55-abs(i.ribbon.x))*saturate(radius*2);
                return half4(half3(.43,.235,.13)+i.glint,coverage*i.ribbon.z*.29);
            }
            ENDHLSL
        }
    }
}
