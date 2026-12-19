//-------------------------------------------------------------------------------------
// Battle Overhaul road decal: HDRP's DecalData.hlsl with parallax occlusion mapping, tyre ruts and soft ragged edges.
// Road space: texCoords.x runs across the road (0..1), texCoords.y along it, both in road widths (the C# side sets the
// projector's uv scale/bias so consecutive projectors continue the same coordinates). _RoadWidth turns them to metres.
//
// Ruts: four wheel ruts (two lanes). Along the road each rut wanders, narrows and widens, deepens and fades out, and
// has fresh tread marks only in stretches. These per-rut values change over metres, so they are worked out once per
// pixel (RutsAt) and the parallax search only evaluates the cross profile.
//-------------------------------------------------------------------------------------
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Packing.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Sampling/SampleUVMapping.hlsl"

TEXTURE2D(_HeightMap);
SAMPLER(sampler_HeightMap);
float _RoadWidth;       // metres per road unit
float _Tiling;          // texture repeats per road width
float _ParallaxDepth;   // full relief depth, in road widths
float _TexRelief;       // share of the relief taken by the texture's own height map
float4 _RutCentres;     // rut centre lines, across (0..1)
float _RutWidth;        // rut half width, metres
float _RutWander;       // rut side-to-side wander, metres
float _RutDepth;        // rut depth, share of the relief
float _RutBerm;         // raised lip beside a rut, share of the rut depth
float _TreadDepth;      // tread lugs inside the ruts, share of the relief
float _TreadPitch;      // lug spacing, metres
float _TreadShare;      // share of the road where tread marks are fresh
float _RutDarken;       // albedo multiplier at the bottom of a rut
float _RutSmooth;       // smoothness added in ruts (packed)
float _EdgeFade;        // edge fade width, metres
float _EdgeNoise;       // edge raggedness, metres
float _Patchiness;      // large-scale colour variation
float4 _GrassTint;      // colour of grass flecks between the ruts (a = amount)
float _ParallaxSteps;

// ---- noise -------------------------------------------------------------------------

float RdHash(float2 p)
{
    p = frac(p * float2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return frac(p.x * p.y);
}

float RdNoise(float2 p)
{
    float2 i = floor(p), f = frac(p);
    float2 u = f * f * (3.0 - 2.0 * f);
    float a = RdHash(i), b = RdHash(i + float2(1, 0)), c = RdHash(i + float2(0, 1)), d = RdHash(i + float2(1, 1));
    return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
}

float RdNoise1(float x, float seed) { return RdNoise(float2(x, seed * 17.13)); }

float RdFbm(float2 p)
{
    return RdNoise(p) * 0.55 + RdNoise(p * 2.03 + 7.1) * 0.3 + RdNoise(p * 4.11 + 3.7) * 0.15;
}

// ---- ruts --------------------------------------------------------------------------

struct Ruts
{
    float4 c;   // centre, metres across
    float4 w;   // half width, metres
    float4 d;   // depth, share of the relief
    float4 t;   // tread freshness 0..1
};

Ruts RutsAt(float ym)
{
    Ruts r;
    [unroll] for (int i = 0; i < 4; i++)
    {
        float s = i * 3.7 + 1.3;
        // The two wheels of a lane wander together, with a little play of their own.
        float lane = (RdNoise1(ym / 22.0, (i < 2 ? 1 : 2) * 5.1) - 0.5) * 2.0;
        float own = (RdNoise1(ym / 7.0, s) - 0.5) * 2.0;
        r.c[i] = _RutCentres[i] * _RoadWidth + _RutWander * (lane * 0.8 + own * 0.25);
        r.w[i] = _RutWidth * (0.75 + 0.6 * RdNoise1(ym / 5.0, s + 2.0));
        float depth = RdNoise1(ym / 11.0, s + 4.0);
        r.d[i] = _RutDepth * lerp(0.3, 1.0, smoothstep(0.15, 0.65, depth)) * (0.7 + 0.3 * RdNoise1(ym / 3.0, s + 6.0));
        r.t[i] = smoothstep(1.0 - _TreadShare, 1.0 - _TreadShare + 0.15, RdNoise1(ym / 6.0, s + 8.0));
    }
    return r;
}

// Depth below the road top (share of the relief) at a point, and how much of it is rut (for colour).
float RutDepth(Ruts r, float xm, float ym, out float rutAmount)
{
    float depth = 0.0;
    rutAmount = 0.0;
    [unroll] for (int i = 0; i < 4; i++)
    {
        float dx = (xm - r.c[i]) / r.w[i];
        float dip = exp(-dx * dx * 2.2);
        float lip = exp(-pow((abs(dx) - 1.35) / 0.45, 2.0)) * _RutBerm;
        float lug = 0.0;
        if (r.t[i] > 0.001)
        {
            // Lugs across the tread, slightly angled; broken up where the mark has crumbled.
            float ph = frac(ym / _TreadPitch + abs(dx) * 0.35);
            lug = smoothstep(0.0, 0.12, ph) * (1.0 - smoothstep(0.38, 0.5, ph));
            lug *= r.t[i] * step(abs(dx), 1.0) * smoothstep(0.3, 0.6, RdNoise(float2(xm * 6.0, ym * 3.0)));
        }
        float di = r.d[i] * (dip - lip) - dip * lug * _TreadDepth;
        depth += di;
        rutAmount = max(rutAmount, dip * saturate(r.d[i] / max(_RutDepth, 1e-3)));
    }
    return depth;
}

// Surface height in 0..1 (1 = road top), from the texture and the ruts.
float RoadHeight(Ruts ruts, float2 r, float2 dx, float2 dy)
{
    float tex = SAMPLE_TEXTURE2D_GRAD(_HeightMap, sampler_HeightMap, r * _Tiling, dx * _Tiling, dy * _Tiling).r;
    float amount;
    float d = RutDepth(ruts, r.x * _RoadWidth, r.y * _RoadWidth, amount);
    return saturate(1.0 - _TexRelief * (1.0 - tex) - d);
}

float2 RoadParallax(Ruts ruts, float2 r, float3 viewTS, float2 dx, float2 dy)
{
    float z = max(viewTS.z, 0.15);
    float2 shift = -viewTS.xy / z * _ParallaxDepth;
    float steps = lerp(_ParallaxSteps, 8.0, saturate(viewTS.z));
    float layer = 1.0 / steps;
    float curH = 1.0;
    float2 uv = r;
    float h = RoadHeight(ruts, uv, dx, dy);
    float prevH = h;
    float2 prevUV = uv;
    [loop] for (int i = 0; i < 48; i++)
    {
        if (i >= (int)steps || h >= curH) break;
        prevUV = uv; prevH = h;
        curH -= layer;
        uv += shift * layer;
        h = RoadHeight(ruts, uv, dx, dy);
    }
    float after = h - curH;
    float before = prevH - (curH + layer);
    float w = after / (after - before + 1e-5);
    return lerp(uv, prevUV, saturate(w));
}

void GetSurfaceData(FragInputs input, float3 V, PositionInputs posInput, float angleFadeFactor, out DecalSurfaceData surfaceData)
{
#if (SHADERPASS == SHADERPASS_DBUFFER_PROJECTOR) || (SHADERPASS == SHADERPASS_FORWARD_EMISSIVE_PROJECTOR)
    float4x4 normalToWorld = UNITY_ACCESS_INSTANCED_PROP(Decal, _NormalToWorld);
    float fadeFactor = clamp(normalToWorld[0][3], 0.0f, 1.0f) * angleFadeFactor;
    float2 scale = float2(normalToWorld[3][0], normalToWorld[3][1]);
    float2 offset = float2(normalToWorld[3][2], normalToWorld[3][3]);
    float2 texCoords = input.texCoord0.xy * scale + offset;
    float3 axT = normalize(float3(normalToWorld[0][0], normalToWorld[1][0], normalToWorld[2][0]));
    float3 axB = normalize(float3(normalToWorld[0][1], normalToWorld[1][1], normalToWorld[2][1]));
    float3 axN = normalize(float3(normalToWorld[0][2], normalToWorld[1][2], normalToWorld[2][2]));
#elif (SHADERPASS == SHADERPASS_DBUFFER_MESH) || (SHADERPASS == SHADERPASS_FORWARD_EMISSIVE_MESH)
    #ifdef LOD_FADE_CROSSFADE
    LODDitheringTransition(ComputeFadeMaskSeed(V, posInput.positionSS), unity_LODFade.x);
    #endif
    float fadeFactor = _DecalBlend.x;
    float2 texCoords = input.texCoord0.xy;
    float3 axT = normalize(input.tangentToWorld[0]);
    float3 axB = normalize(input.tangentToWorld[1]);
    float3 axN = normalize(input.tangentToWorld[2]);
#endif

    float W = _RoadWidth;
    float xm = texCoords.x * W, ym = texCoords.y * W;
    Ruts ruts = RutsAt(ym);

    float3 viewTS = float3(dot(V, axT), dot(V, axB), dot(V, axN));
    float2 dx = ddx(texCoords), dy = ddy(texCoords);
    float2 r = RoadParallax(ruts, texCoords, viewTS, dx, dy);
    float2 tuv = r * _Tiling;
    float2 tdx = dx * _Tiling, tdy = dy * _Tiling;

    float rut;
    float depthHere = RutDepth(ruts, r.x * W, r.y * W, rut);
    float texH = SAMPLE_TEXTURE2D_GRAD(_HeightMap, sampler_HeightMap, tuv, tdx, tdy).r;

    // Only near-level ground takes the road: surfaces facing away from the projection (wheels, hull sides, ditch walls)
    // are left alone. The geometric normal comes from the depth buffer.
    float3 nGeo = normalize(cross(ddy(posInput.positionWS), ddx(posInput.positionWS)));
    fadeFactor *= smoothstep(0.3, 0.55, abs(dot(nGeo, axN)));

    // Ragged edges: each side wanders on its own over a few metres, with fine crumbling from the texture.
    float side = texCoords.x < 0.5 ? 0.0 : 1.0;
    float wob = (RdFbm(float2(ym / 2.5, side * 31.0)) - 0.5) * 2.0;
    float edgeM = min(xm, W - xm) - _EdgeNoise * (0.5 + 0.5 * wob) - (1.0 - texH) * 0.25;
    fadeFactor *= smoothstep(0.0, _EdgeFade, edgeM);

    float albedoMapBlend = fadeFactor;
    float maskMapBlend = _DecalMaskMapBlueScale * fadeFactor;

    ZERO_INITIALIZE(DecalSurfaceData, surfaceData);

    surfaceData.baseColor = _BaseColor;
#ifdef _COLORMAP
    surfaceData.baseColor *= SAMPLE_TEXTURE2D_GRAD(_BaseColorMap, sampler_BaseColorMap, tuv, tdx, tdy);
#endif
    // Broad dry/damp patches, darker ruts, and grass flecks on the less driven ground between and beside the ruts.
    float patch = RdFbm(float2(xm / 6.0, ym / 9.0));
    surfaceData.baseColor.rgb *= 1.0 + (patch - 0.5) * 2.0 * _Patchiness;
    surfaceData.baseColor.rgb *= lerp(1.0, _RutDarken, rut);
    float untrodden = 1.0 - saturate(rut * 1.6);
    float flecks = smoothstep(0.62, 0.8, RdFbm(float2(xm * 1.3, ym * 1.3)) + (1.0 - texH) * 0.25);
    surfaceData.baseColor.rgb = lerp(surfaceData.baseColor.rgb, _GrassTint.rgb, flecks * untrodden * _GrassTint.a);
    surfaceData.baseColor.w *= fadeFactor;
    albedoMapBlend = surfaceData.baseColor.w;
#ifndef _MATERIAL_AFFECTS_ALBEDO
    surfaceData.baseColor.w = 0.0;
#endif

#ifdef _MATERIAL_AFFECTS_MASKMAP
    #ifdef _MASKMAP
    surfaceData.mask = SAMPLE_TEXTURE2D_GRAD(_MaskMap, sampler_MaskMap, tuv, tdx, tdy);
    maskMapBlend *= surfaceData.mask.z;
    #ifdef DECALS_4RT
    surfaceData.mask.x = lerp(_MetallicRemapMin, _MetallicRemapMax, surfaceData.mask.x);
    surfaceData.mask.y = lerp(_AORemapMin, _AORemapMax, surfaceData.mask.y) * lerp(1.0, 0.85, rut);
    #endif
    surfaceData.mask.z = saturate(lerp(_SmoothnessRemapMin, _SmoothnessRemapMax, surfaceData.mask.w) + rut * _RutSmooth);
    #else
    #ifdef DECALS_4RT
    surfaceData.mask.x = _Metallic;
    surfaceData.mask.y = _AO;
    #endif
    surfaceData.mask.z = saturate(_Smoothness + rut * _RutSmooth);
    #endif
    surfaceData.mask.w = _MaskBlendSrc ? maskMapBlend : albedoMapBlend;
#endif

#ifdef _MATERIAL_AFFECTS_NORMAL
    #ifdef _NORMALMAP
    float3 nTex = UnpackNormalMapRGorAG(SAMPLE_TEXTURE2D_GRAD(_NormalMap, sampler_NormalMap, tuv, tdx, tdy));
    #else
    float3 nTex = float3(0.0, 0.0, 1.0);
    #endif
    // Rut slopes from the procedural depth (the texture's relief is already in its normal map).
    const float e = 0.03; // metres
    float a0;
    float dU = RutDepth(ruts, r.x * W + e, r.y * W, a0);
    float dV = RutDepth(ruts, r.x * W, r.y * W + e, a0);
    // Depth in relief shares → metres: × (_ParallaxDepth × W).
    float2 slope = -float2(dU - depthHere, dV - depthHere) / e * (_ParallaxDepth * W);
    float3 nRut = normalize(float3(-slope, 1.0));
    float3 normalTS = normalize(float3(nTex.xy + nRut.xy, nTex.z * nRut.z));

    #ifdef DECAL_SURFACE_GRADIENT
    float2 deriv = ConvertTangentSpaceNormalToHeightMapGradient(normalTS.xy, rcp(max(normalTS.z, 1e-3)), 1.0);
    surfaceData.normalWS.xyz = SurfaceGradientFromTBN(deriv, axT, axB);
    #else
    surfaceData.normalWS.xyz = normalize(normalTS.x * axT + normalTS.y * axB + normalTS.z * axN);
    #endif
    surfaceData.normalWS.w = _NormalBlendSrc ? maskMapBlend : albedoMapBlend;
#endif

    surfaceData.MAOSBlend.xy = float2(surfaceData.mask.w, surfaceData.mask.w);
}
