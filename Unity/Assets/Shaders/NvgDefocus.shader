// The objective's defocus (GogglesDefocus.cs): a point d from a lens of aperture D focused at s spread over a disc
// of even light, diameter D·|1/d − 1/s| seen from the lens; nearer, easing toward a most (the lens's own grows without
// end, and a thing a few centimetres off is spread over the whole field).
// _DefocusLens: x 1/s; y a disc's radius in quarter-size pixels per unit of |1/d − 1/s| (half the aperture over the
// quarter-size pixel's angle); z how far the objective is ahead of the camera; w the radius it eases toward.
// What is near: spread by more than a quarter-size pixel. A magnified sight's lens (its picture at infinity) is not; nor
// what is seen through a sight's window or any opening: there the frame has what lies beyond.
// Pass 1: what is near, at a quarter of the size, premultiplied by how much of the sixteen pixels under it it covers
//         times how near it is (Front: the nearer the more).
// Pass 2: its discs' radius: red the radius times the cover, green the cover (halved as the levels are, the radius
//         stays the cover's mean).
// Pass 3: what is not near, the same way.
// Pass 4: each pixel of a level drawn as its disc (procedural, six vertices a pixel), added; only radii in its band.
// Pass 5: the frame as the lens lays it on the tube: what is near, spread, over what lies behind it, as solid as
//         its own shape blurred wide (_Shape: a soft outline, a thin thing gone). Behind a near thing the frame has only the
//         thing itself: what is about it, filled in from its edge inward (finest first), stands for what lies behind it.
// Pass 6: how much of each part of the frame is spread (0 to 1), for the tube's grain (EaseGrain).
// Pass 8: a Gaussian of four texels' spread along _Step (the near shape's soft outline, GogglesDefocus.cs).
// Pass 7: a level halved: four bilinear taps a texel apart, the four by four under it weighted as a tent, smoother
//         from frame to frame than the two by two alone.
// Pass 9: the frame at a quarter of the size, and how near (alpha). Pass 10: the disc's radius (r), how near (g),
//         how near times Front (b). Pass 11: a square min (_Mode 0) or max (1) of red along _Step, _Radius texels.
// Pass 12: 1 where green is above _Thresh. Pass 13: red times _Scale, added. Pass 14: the tuner's layers (_Which 0
//         the thick parts' colour by weight, 1 the thin parts', 2 the thick parts' cover and what they close about
//         (r) and the thin parts' (g)), each only its band's share (_BandHat). Pass 15: a Gaussian of _Sigma texels
//         along _Step. Pass 16: added as it is. Pass 17: the mean of this frame's and the last frame's (_Prev).
//         Pass 18: _Take of this frame's, the rest the kept (_History) held within this frame's three by three.
// Pass 19: where either eye looks at an eyepiece's glass (_GlassA, _GlassB: the eyes' glass maps), at a sixteenth of the
//         frame's size; spread (pass 11) it is _Region: only there is the frame worked on (InRegion), elsewhere the
//         passes give back at once. The blurred frame is only ever seen through the eyepieces.
// Pass 20: each depth texel's nearest eye depth of itself and its four diagonal neighbours, for pass 10.
// Pass 21: the picture less _Other; pass 22: the two together, no less than none (the heat over a tube, HeatNear).
// Pass 23: at the end.
// Pass 0 is left empty, so the others keep their numbers.
Shader "KNvgsVanilla/Defocus" {
 Properties { _MainTex ("frame", 2D) = "black" {} }
 CGINCLUDE
  #include "UnityCG.cginc"
  // Given by a command buffer (GogglesDefocus.cs), as globals: what changes from pass to pass would hold only its last
  // value as a property of the material. Under names of our own, so that no shader of the game's takes them up.
  #define _Step _KNvgsVanillaNear_Step
  #define _Radius _KNvgsVanillaNear_Radius
  #define _Mode _KNvgsVanillaNear_Mode
  #define _Sigma _KNvgsVanillaNear_Sigma
  #define _Which _KNvgsVanillaNear_Which
  #define _Thresh _KNvgsVanillaNear_Thresh
  #define _BandHat _KNvgsVanillaNear_BandHat
  #define _EncIn _KNvgsVanillaNear_EncIn
  #define _Far0 _KNvgsVanillaNear_Far0
  #define _Far1 _KNvgsVanillaNear_Far1
  #define _Far2 _KNvgsVanillaNear_Far2
  #define _Far3 _KNvgsVanillaNear_Far3
  #define _ScopeLens _KNvgsVanillaNear_ScopeLens
  #define _ScopeSoft _KNvgsVanillaNear_ScopeSoft
  #define _LThickW _KNvgsVanillaNear_LThickW
  #define _MaskW _KNvgsVanillaNear_MaskW
  #define _QColor _KNvgsVanillaNear_QColor
  #define _QRad _KNvgsVanillaNear_QRad
  #define _Closed _KNvgsVanillaNear_Closed
  #define _LThickB _KNvgsVanillaNear_LThickB
  #define _MaskB _KNvgsVanillaNear_MaskB
  #define _Seam _KNvgsVanillaNear_Seam
  #define _Region _KNvgsVanillaNear_Region
  #define _RegionLens _KNvgsVanillaNear_RegionLens
  #define _RegionWide _KNvgsVanillaNear_RegionWide
  #define _NearestZ _KNvgsVanillaNear_NearestZ
  #define _History _KNvgsVanillaNear_History
  // (the source's texel, given with it)
  #define _MainTex_TexelSize _KNvgsVanillaNearTexel
  sampler2D _MainTex;
  float4 _MainTex_TexelSize;
  UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
  Texture2D _ScopeLens, _ScopeSoft, _Src, _Coc;
  Texture2D _NearAcc0, _NearAcc1, _NearAcc2, _NearAcc3, _Far0, _Far1, _Far2, _Far3, _Shape, _ShapeWide, _Cover, _CoverWide, _FarSoft;
  float2 _Step;   // a Gaussian's direction, in texels
  SamplerState sampler_linear_clamp, sampler_point_clamp;
  float _ScopeOn;
  float4 _DefocusLens;
  float2 _TanHalf;
  float4 _Grid;   // a level's width and height; z −1 where a render texture's up is flipped; w its pixel in quarter-size ones
  float2 _Band;   // the radii (quarter-size pixels) a level draws: above x, up to y
  // The look chosen on the tuner page (_build/tuner.html), all at a quarter of the frame's size:
  Texture2D _LThickW, _MaskW;
  Texture2D _QColor, _QRad, _Thick, _Closed, _LThickB, _LThinB, _LThinF, _MaskB, _MaskF, _Seam;
  float _Radius, _Mode, _Sigma, _Which, _Thresh, _Scale, _ThinNear;
  float3 _BandHat;   // a band of radii: rising from x to its middle y, falling to z (x < 0: whole below; z huge: whole above)
  float _EncIn;      // 1: this band also takes what the near parts close about

  // Where the frame is worked on: about the eyepieces' glass as the eyes see it (_Region, pass 19 spread), and the glass
  // itself (_RegionLens). All over the frame while there is no such map (_UseRegion 0), and as the maps are made.
  // (Every tap within what these gate is taken at a set level, tex2Dlod: a tap that works its own level out cannot
  // stand inside a branch, and the compiler then takes both ways.)
  Texture2D _Region, _RegionLens, _GlassA, _GlassB;
  float _UseRegion;
  float2 _RegionTexel;
  // The tubes' own fields (1.9.21): an eyepiece shows the frame only within its tube's cone about its axis (40 degrees
  // and the fade past it, NvgEyes.cginc); beyond it the tube's black wall, though the glass fills the eye's view (the
  // region by the glass alone was the whole frame, the log of 1.9.20). _ConeAxis: each tube's axis in the frame's terms
  // (x right, y up, z ahead), w 1 where it counts; _ConeCos the cosines of how far off an axis: x the field and its
  // fade, y and the heavy passes' reach, z and the fill's.
  float4 _ConeAxis[4];
  float3 _ConeCos;
  float _UseCone;
  float ConeNearest(float2 uv) {
   float3 ray = normalize(float3((uv * 2 - 1) * _TanHalf, 1));
   float best = -1;
   for (int k = 0; k < 4; k++)
    if (_ConeAxis[k].w > 0.5) best = max(best, dot(ray, _ConeAxis[k].xyz));
   return best;
  }
  bool InCone(float2 uv, float limit) { return _UseCone < 0.5 || ConeNearest(uv) >= limit; }
  bool InRegion(float2 uv) {
   if (!InCone(uv, _ConeCos.y)) return false;
   return _UseRegion < 0.5 || _Region.SampleLevel(sampler_linear_clamp, uv, 0).r > 0.001;
  }
  // Wider (_RegionWide, the glass spread by as far as the widest fill blur reaches): where what lies behind a near
  // thing is taken from (pass 3).
  Texture2D _RegionWide;
  bool InRegionWide(float2 uv) {
   if (!InCone(uv, _ConeCos.z)) return false;
   return _UseRegion < 0.5 || _RegionWide.SampleLevel(sampler_linear_clamp, uv, 0).r > 0.001;
  }
  bool OnGlass(float2 uv) {
   if (!InCone(uv, _ConeCos.x)) return false;
   return _UseRegion < 0.5 || _RegionLens.SampleLevel(sampler_linear_clamp, uv, 0).r > 0.001;
  }
  // The frame's own texel (set by GogglesDefocus.cs): Unity's _CameraDepthTexture_TexelSize is a global that the
  // other cameras that make a depth texture (the eyes', the sight's) set to their own size, and from frame to frame the
  // reach of the nearest-depth taps below changed with it, and every near thing's outline flickered.
  float4 _DepthTexel;
  float4 _DepthJitter;   // where in the depth the picture's point is, from it (UV): the camera's jitter this frame
  // A disc's radius (quarter-size pixels) for what the frame shows at uv: none through a sight's lens. Taken from the
  // nearest depth within two pixels each way: along a near thing's outline the frame's colour is the thing's and what
  // lies beyond mixed (smoothed, scaled), while its depth is one or the other, and a ring of the thing's colour was
  // left out of what is near and stayed sharp.
  // Through a magnified sight: its lens stays as it is, its picture at infinity. (Until dev.25 a margin about the lens too: the
  // face of the sight's rim, some 20 cm from the eye, stood sharp in the middle of a blurred gun; the user saw it.)
  float _Aspect;
  // How much of uv is a magnified sight's lens, 0 to 1: its mask as it is seen past the rim, its edge eased already
  // (NvgIrAdd.shader, pass 2; a stepped one drew a jagged ring that flickered), and a little inside it, where the frame's own
  // pixels have none of the rim's light.
  float ScopeNear(float2 uv) {
   if (_ScopeOn < 0.5) return 0;
   return smoothstep(0.4, 0.9, _ScopeLens.SampleLevel(sampler_linear_clamp, uv, 0).r);
  }
  // A small layer laid up to the frame's size by a cubic B-spline (four bilinear taps): by one bilinear tap its slopes break at
  // every small pixel, and as the gun moved over them its outlines rippled, eight pixels a step (the user's, 2026-12-24).
  float4 Smooth(Texture2D layer, float2 uv) {
   float2 size;
   layer.GetDimensions(size.x, size.y);
   float2 at = uv * size - 0.5, f = frac(at), g = 1 - f;
   at -= f;
   float2 w0 = g * g * g / 6, w3 = f * f * f / 6, w1 = 2.0 / 3 - 0.5 * f * f * (2 - f), w2 = 1 - w0 - w1 - w3;
   float2 a = w0 + w1, b = w2 + w3;
   float2 p = (at + w1 / a - 0.5) / size, q = (at + 1.5 + w3 / b) / size;
   return (layer.SampleLevel(sampler_linear_clamp, p, 0) * a.x + layer.SampleLevel(sampler_linear_clamp, float2(q.x, p.y), 0) * b.x) * a.y
    + (layer.SampleLevel(sampler_linear_clamp, float2(p.x, q.y), 0) * a.x + layer.SampleLevel(sampler_linear_clamp, q, 0) * b.x) * b.y;
  }
  // How much of the sight's picture is seen there, 0 at its lens's edge to 1 further in. The rim about it stands out of focus before
  // the objective and covers part of it for what is seen close by the rim: the picture stays sharp and dims into the rim, over as
  // much as the rim is blurred (_ScopeSoft: the lens's mask blurred so). (Until 1.0.1 it ended within a few pixels, a round
  // cut in the blurred rim.) Inwards only: outside the lens there is no picture to show.
  float ScopeShown(float2 uv) {
   if (_ScopeOn < 0.5) return 0;
   return saturate(Smooth(_ScopeSoft, uv).r * 2 - 1);
  }
  float Radius(float2 uv) {
   float scope = ScopeNear(uv);
   if (scope > 0.999)
    return 0;
   float2 o = 2 * _DepthTexel.xy;
   float2 picture = uv;
   uv += _DepthJitter.xy;
   float raw = SAMPLE_DEPTH_TEXTURE_LOD(_CameraDepthTexture, float4(uv, 0, 0));
   float z = LinearEyeDepth(raw);
   z = min(z, LinearEyeDepth(SAMPLE_DEPTH_TEXTURE_LOD(_CameraDepthTexture, float4(uv + float2(o.x, o.y), 0, 0))));
   z = min(z, LinearEyeDepth(SAMPLE_DEPTH_TEXTURE_LOD(_CameraDepthTexture, float4(uv + float2(-o.x, o.y), 0, 0))));
   z = min(z, LinearEyeDepth(SAMPLE_DEPTH_TEXTURE_LOD(_CameraDepthTexture, float4(uv + float2(o.x, -o.y), 0, 0))));
   z = min(z, LinearEyeDepth(SAMPLE_DEPTH_TEXTURE_LOD(_CameraDepthTexture, float4(uv + float2(-o.x, -o.y), 0, 0))));
   float2 ray = (picture * 2 - 1) * _TanHalf;
   float d = max(z * sqrt(1 + dot(ray, ray)) - _DefocusLens.z, 0.001);
   float lens = _DefocusLens.y * abs(1 / d - _DefocusLens.x);
   return _DefocusLens.w * (1 - exp(-lens / _DefocusLens.w)) * (1 - scope);
  }
  // The radius of the depth's own texel (its index in the depth texture, as it is), at the picture's point it shows
  // (its centre less the jitter): what is nearest in it and its four neighbours one texel out each way diagonally.
  float4 _DepthSize;   // the depth texture's width, height, and one over each
  float _TapSpread;    // the small grid's pixel in quarter-size ones (2 at an eighth)
  float _DepthTaps;    // the depth's texels across a small pixel's tent (pass 10), at most 15
  // Each depth texel's nearest of itself and its four diagonal neighbours, as eye depth (pass 20): made once a frame,
  // where pass 10 took it again for each of the forty-nine texels of each quarter-size pixel.
  Texture2D _NearestZ;
  float NearestZ(float2 du) {
   float2 o = _DepthSize.zw;
   float z = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE_LOD(_CameraDepthTexture, float4(du, 0, 0)));
   z = min(z, LinearEyeDepth(SAMPLE_DEPTH_TEXTURE_LOD(_CameraDepthTexture, float4(du + float2(o.x, o.y), 0, 0))));
   z = min(z, LinearEyeDepth(SAMPLE_DEPTH_TEXTURE_LOD(_CameraDepthTexture, float4(du + float2(-o.x, o.y), 0, 0))));
   z = min(z, LinearEyeDepth(SAMPLE_DEPTH_TEXTURE_LOD(_CameraDepthTexture, float4(du + float2(o.x, -o.y), 0, 0))));
   z = min(z, LinearEyeDepth(SAMPLE_DEPTH_TEXTURE_LOD(_CameraDepthTexture, float4(du + float2(-o.x, -o.y), 0, 0))));
   return z;
  }
  float RadiusTexel(float2 texel, out float2 picture) {
   float2 du = (texel + 0.5) * _DepthSize.zw;
   picture = du - _DepthJitter.xy;
   float scope = ScopeNear(picture);
   if (scope > 0.999)
    return 0;
   float z = _NearestZ.SampleLevel(sampler_point_clamp, du, 0).r;
   float2 ray = (picture * 2 - 1) * _TanHalf;
   float d = max(z * sqrt(1 + dot(ray, ray)) - _DefocusLens.z, 0.001);
   float lens = _DefocusLens.y * abs(1 / d - _DefocusLens.x);
   return _DefocusLens.w * (1 - exp(-lens / _DefocusLens.w)) * (1 - scope);
  }
  // How much of a point is near (spread by its disc), the rest left sharp: none below half a small pixel, all from two and a
  // half at the game's own fields (_NearFrom; the same angles at a wider one, where a gun's far half was left partly sharp), eased between, so no line is seen where the spreading begins along a surface going away.
  float2 _NearFrom;
  float Nearness(float r) { return smoothstep(_NearFrom.x, _NearFrom.y, r); }
  bool IsNear(float r) { return Nearness(r) > 0; }
  // How much a near point counts in the colour of what is near about it: the nearer the more (the square of its
  // disc's radius against the most), so a nearer thing stands in front of what is behind it when both are blurred
  // together: a bright floor a metre off showed through a dark gun a third of that away.
  float Front(float r) { float k = r / _DefocusLens.w; return k * k + 0.02; }

  float4 Near(float2 uv) {
   float4 n = _NearAcc0.SampleLevel(sampler_linear_clamp, uv, 0) + _NearAcc1.SampleLevel(sampler_linear_clamp, uv, 0)
    + _NearAcc2.SampleLevel(sampler_linear_clamp, uv, 0) + _NearAcc3.SampleLevel(sampler_linear_clamp, uv, 0);
   return n.a > 1 ? n / n.a : n;
  }
  float4 Far(int level, float2 uv) {
   if (level <= 0) return Smooth(_Far0, uv);
   if (level == 1) return Smooth(_Far1, uv);
   if (level == 2) return Smooth(_Far2, uv);
   return Smooth(_Far3, uv);
  }
 ENDCG
 SubShader {
  Cull Off ZWrite Off ZTest Always
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   float4 frag (v2f_img i) : SV_Target { return 0; }
   ENDCG
  }
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   #pragma target 3.5
   float4 frag (v2f_img i) : SV_Target {
    float2 t = _MainTex_TexelSize.xy;
    float4 sum = 0;
    for (int y = 0; y < 4; y++)
     for (int x = 0; x < 4; x++) {
      float2 uv = i.uv + (float2(x, y) - 1.5) * t;
      float r = Radius(uv);
      sum += float4(tex2D(_MainTex, uv).rgb, 1) * Nearness(r) * Front(r);
     }
    return sum / 16;
   }
   ENDCG
  }
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   #pragma target 3.5
   float4 frag (v2f_img i) : SV_Target {
    float2 t = _MainTex_TexelSize.xy;
    float2 sum = 0;
    for (int y = 0; y < 4; y++)
     for (int x = 0; x < 4; x++) {
      float r = Radius(i.uv + (float2(x, y) - 1.5) * t);
      sum += float2(r, 1) * Nearness(r);
     }
    return float4(sum / 16, 0, 0);
   }
   ENDCG
  }
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   #pragma target 3.5
   float4 frag (v2f_img i) : SV_Target {
    float2 t = _MainTex_TexelSize.xy;
    // only as far about the glass as the fill's widest blur reaches into it
    if (!InRegionWide(i.uv))
     return 0;
    float4 sum = 0;
    for (int y = 0; y < 4; y++)
     for (int x = 0; x < 4; x++) {
      float2 uv = i.uv + (float2(x, y) - 1.5) * t;
      // a magnified sight's picture kept out of what lies behind the gun: it shows only within the sight's own field,
      // and taken in, its bright parts (an IR laser's dot) spread over the sight's rim as a glow
      sum += float4(tex2D(_MainTex, uv).rgb, 1) * (1 - _QRad.SampleLevel(sampler_linear_clamp, uv, 0).g) * (1 - ScopeNear(uv));
     }
    return sum / 16;
   }
   ENDCG
  }
  Pass {
   Blend One One
   CGPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #pragma target 3.5
   struct v2f {
    float4 pos : SV_POSITION;
    float2 off : TEXCOORD0;
    nointerpolation float4 col : TEXCOORD1;
    nointerpolation float r : TEXCOORD2;
   };
   static const float2 Corners[6] = { float2(-1, -1), float2(1, -1), float2(1, 1), float2(-1, -1), float2(1, 1), float2(-1, 1) };
   v2f vert (uint id : SV_VertexID) {
    v2f o;
    uint quad = id / 6, corner = id % 6;
    uint w = (uint)_Grid.x;
    float2 cell = float2(quad % w, quad / w) + 0.5;
    float2 uv = cell / _Grid.xy;
    float4 c = _Src.SampleLevel(sampler_point_clamp, uv, 0);
    float2 coc = _Coc.SampleLevel(sampler_point_clamp, uv, 0).rg;
    float quarter = coc.y > 1e-5 ? coc.x / coc.y : 0;
    bool drawn = c.a > 1e-5 && quarter > _Band.x && quarter <= _Band.y;
    float r = max(quarter / _Grid.w, 0.5);   // in this level's pixels
    float2 off = Corners[corner] * (r + 1);
    float2 p = (cell + off) / _Grid.xy * 2 - 1;
    p.y *= _Grid.z;
    o.pos = drawn ? float4(p, 0.5, 1) : float4(2, 2, 2, 1);
    o.off = off;
    o.col = c;
    o.r = r;
    return o;
   }
   // The area under a disc of radius r whose edge falls off over a pixel (as drawn below), so the light is kept.
   float Area(float r) {
    float a = max(r - 0.5, 0), b = r + 0.5;
    return UNITY_PI * a * a + 2 * UNITY_PI * (b * b * b / 6 - b * a * a / 2 + a * a * a / 3);
   }
   float4 frag (v2f i) : SV_Target {
    float cover = saturate(i.r + 0.5 - length(i.off));
    return i.col * (cover / Area(i.r));
   }
   ENDCG
  }
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   #pragma target 3.5
   float4 frag (v2f_img i) : SV_Target {
    float4 f = tex2D(_MainTex, i.uv);
    // Through a magnified sight's lens and about it (its eyepiece's ring): its own picture, as it is, eased out.
    float scopeKeep = ScopeNear(i.uv), scopeShown = scopeKeep > 0 ? ScopeShown(i.uv) : 0;
    if (scopeKeep > 0.999 && scopeShown > 0.995)
     return f;
    // Not on an eyepiece's glass: not seen, the frame as it is.
    if (!OnGlass(i.uv))
     return f;
    // The look chosen on the tuner page, laid over the frame:
    //  colour: the thick parts (blurred a little), the thin parts (blurred wide) and a wider wash of the thin parts,
    //  each weighted by how near (Front), averaged together;
    //  how solid: the thick parts' cover (and what they close about) blurred a little, and the thin parts' wash, the
    //  more of it shown the less there is (a / (a + 0.3 (1 - a))); the thin parts themselves go into what lies behind.
    // Nothing near here, nor about it (no cover, no share, no seam): the frame as it is, as what follows would give,
    // without its dozen taps (most of the glass, on 1.9.19 every pixel of it).
    float near = _QRad.SampleLevel(sampler_linear_clamp, i.uv, 0).g;
    float seamHere = _Seam.SampleLevel(sampler_linear_clamp, i.uv, 0).r;
    float cover = saturate(_MaskB.SampleLevel(sampler_linear_clamp, i.uv, 0).r);
    float wa = _LThickW.SampleLevel(sampler_linear_clamp, i.uv, 0).a;
    if (near <= 0 && seamHere <= 0 && cover <= 0 && wa <= 0 && scopeKeep <= 0)
     return f;
    near = Smooth(_QRad, i.uv).g;
    seamHere = Smooth(_Seam, i.uv).r;
    cover = saturate(Smooth(_MaskB, i.uv).r);
    wa = Smooth(_LThickW, i.uv).a;
    float4 ck = Smooth(_LThickB, i.uv);
    float4 cn = Smooth(_LThinB, i.uv);
    float4 cf = Smooth(_LThinF, i.uv);
    float wsum = ck.a + cn.a + cf.a;
    float3 colour = wsum > 1e-6 ? (ck.rgb + cn.rgb + cf.rgb) / wsum : f.rgb;
    // How solid the near parts show: as with a table behind them. There the table is near too and blurred with them,
    // and they show by their share of the weight against it (the gun's Front ten times the table's), so their colour
    // reaches out further and fuller than their cover alone; a far scene counts here as that table (0.08 a point,
    // Front at a quarter of the most), by how much of it is about. By cover alone, against a far scene the gun showed
    // thinner and spread less than with the table behind it.
    // The share taken from the layers blurred wider still (DefocusShareSigma): over a far scene the share lifts a
    // little of the gun about to most of it, and taken from the narrow blur it lifted a pixel of the gun's stepped
    // outline flipping with the breath into a whole patch pulsing; over the wider blur a pixel is as little as it is.
    float wcover = saturate(Smooth(_MaskW, i.uv).r);
    float ak = max(cover, wa / max(wa + 0.08 * (1 - wcover), 1e-6));
    float a2 = saturate(Smooth(_MaskF, i.uv).g);
    float af = a2 / max(a2 + 0.3 * (1 - a2), 1e-6);
    float shown = 1 - (1 - ak) * (1 - af);
    // What lies behind: the frame as it is; where the frame has a near thing itself, and a little about it, what is
    // about it filled in (finest first).
    // How near, from the quarter-size layer (over a tent of the frame's pixels), not the frame's own depth: the depth's
    // edges stepped a pixel this way and that from frame to frame while the colour stood still, and each near thing's
    // outline (and a far target's, a little near) flickered between the frame and what is filled in behind it.
    // (Under a sight's picture too, so what it dims into goes on over its lens's edge as it is outside.)
    float k = max(max(near, saturate(seamHere * 1.5)), scopeKeep);
    float3 fill = 0;
    float found = 0, need = 1;
    for (int level = 0; level < 4 && need > 1e-3; level++) {
     float4 far = Far(level, i.uv);
     if (far.a < 1e-3)
      continue;
     float take = need * saturate(far.a * 2);
     fill += far.rgb / far.a * take;
     found += take;
     need -= take;
    }
    fill = found > 1e-3 ? lerp(colour, fill / found, saturate(found * 2)) : colour;
    float3 behind = lerp(f.rgb, fill, k);
    return float4(lerp(lerp(behind, colour, shown), f.rgb, scopeShown), f.a);
   }
   ENDCG
  }
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   float4 frag (v2f_img i) : SV_Target { return saturate(_Cover.SampleLevel(sampler_linear_clamp, i.uv, 0).r); }
   ENDCG
  }
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   float4 frag (v2f_img i) : SV_Target {
    float2 t = _MainTex_TexelSize.xy;
    return 0.25 * (tex2D(_MainTex, i.uv + float2(-t.x, -t.y)) + tex2D(_MainTex, i.uv + float2(t.x, -t.y))
     + tex2D(_MainTex, i.uv + float2(-t.x, t.y)) + tex2D(_MainTex, i.uv + float2(t.x, t.y)));
   }
   ENDCG
  }
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   float4 frag (v2f_img i) : SV_Target {
    float2 d = _Step * _MainTex_TexelSize.xy;
    float4 sum = 0;
    float total = 0;
    for (int k = -6; k <= 6; k++) {
     float w = exp(-k * k / 32.0);
     sum += tex2D(_MainTex, i.uv + d * k) * w;
     total += w;
    }
    return sum / total;
   }
   ENDCG
  }
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   #pragma target 3.5
   // One of a tent's taps along a side, over 2 * side pixels: where it is from the middle, in pixels, and its weight; two pixels'
   // own weights by one bilinear tap between them.
   float2 TentTap(int n, float side) {
    float from = 2 * n - side;   // the pair's first pixel's near corner
    float a = side - abs(from + 0.5), b = side - abs(from + 1.5);
    return float2(from + 0.5 + b / (a + b), a + b);
   }
   float4 frag (v2f_img i) : SV_Target {
    float2 t = _MainTex_TexelSize.xy;
    // A tent over eight by eight of the frame's pixels (twice the quarter-size pixel), not a box of four: as the gun
    // swayed by less than a quarter-size pixel a box's mean stepped, and the blurred gun moved in steps (jitter).
    // A magnified sight's picture left out of the colour: it is no part of what is near, and taken into the colour of
    // a pixel at its rim, its bright parts (an IR laser) were spread over the rim with the gun, a glow about the lens.
    // By bilinear taps (the frame filtered bilinear for it), each two of its pixels along a side taken by one between them,
    // weighted as the two (TentTap): sixteen. Until 1.9.19 sixty-four taps, each with the nearness of five depth taps that nothing read:
    // 1.3 to 1.8 ms of the 3 the near blur cost (probe of 1.9.15).
    if (!InRegion(i.uv))
     return float4(tex2Dlod(_MainTex, float4(i.uv, 0, 0)).rgb, 0);
    // At an eighth of the size the tent is over sixteen by sixteen, and as many more taps: the sixteen set twice as far apart, up
    // to 3.0.0-dev.42, left half of the pixels out, and a thin bright glint was taken and missed by turns as the gun moved.
    float side = 4 * _TapSpread;
    float3 sum = 0;
    float kept = 0;
    [loop] for (int y = 0; y < 8; y++) {
     if (y >= side) break;
     float2 oy = TentTap(y, side);
     [loop] for (int x = 0; x < 8; x++) {
      if (x >= side) break;
      float2 ox = TentTap(x, side);
      float2 uv = i.uv + float2(ox.x, oy.x) * t;
      float k = (1 - ScopeNear(uv)) * ox.y * oy.y;
      sum += tex2Dlod(_MainTex, float4(uv, 0, 0)).rgb * k;
      kept += k;
     }
    }
    return float4(kept > 0 ? sum / kept : tex2Dlod(_MainTex, float4(i.uv, 0, 0)).rgb, 0);
   }
   ENDCG
  }
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   #pragma target 3.5
   float4 frag (v2f_img i) : SV_Target {
    float2 t = _MainTex_TexelSize.xy;
    // The radius of what is near under the pixel (its mean, weighted by how near), how much of the pixel is near (the
    // mean): the mean of all of it gave a pixel half gun and half far scene a middle radius, the nearest one jumped as a
    // single pixel of the gun's outline flipped.
    // Over the depth's own texels (not the frame's pixels, each taking the texel nearest it): each texel at the
    // picture's point it shows this frame (its centre less the jitter), weighted by a tent of four of the frame's
    // pixels about this pixel's middle at that point. Taken by the frame's pixels, which texel each took jumped as the
    // jitter moved by part of a texel, and what was near flickered at every outline.
    if (!InRegion(i.uv))
     return 0;
    // (a tent of four of the frame's pixels a quarter-size pixel; eight at an eighth: _TapSpread, over _DepthTaps texels)
    float2 reach = 4 * _TapSpread * t;
    float2 first = floor((i.uv + _DepthJitter.xy - reach) * _DepthSize.xy - 0.5);
    float r = 0, near = 0, total = 0;
    [loop] for (int y = 0; y < 15; y++) {
     if (y >= _DepthTaps) break;
     [loop] for (int x = 0; x < 15; x++) {
      if (x >= _DepthTaps) break;
      float2 picture;
      float ri = RadiusTexel(first + float2(x, y), picture);
      float2 o = abs(picture - i.uv) / reach;
      float w = saturate(1 - o.x) * saturate(1 - o.y);
      float ni = Nearness(ri) * w;
      r += ri * ni;
      near += ni;
      total += w;
     }
    }
    r = near > 1e-4 ? r / near : 0;   // the mean radius of what is near under the pixel: it moves on as smoothly as that does
    near /= max(total, 1e-6);
    return float4(r, near, near * Front(r), 0);
   }
   ENDCG
  }
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   #pragma target 3.5
   float4 frag (v2f_img i) : SV_Target {
    float2 d = _Step * _MainTex_TexelSize.xy;
    if (!InRegion(i.uv))
     return 0;
    float v = tex2Dlod(_MainTex, float4(i.uv, 0, 0)).r;
    for (int k = 1; k <= 48; k++) {
     if (k > _Radius) break;
     float a = tex2Dlod(_MainTex, float4(i.uv + d * k, 0, 0)).r, b = tex2Dlod(_MainTex, float4(i.uv - d * k, 0, 0)).r;
     v = _Mode > 0.5 ? max(v, max(a, b)) : min(v, min(a, b));
    }
    return v;
   }
   ENDCG
  }
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   float4 frag (v2f_img i) : SV_Target { float g = tex2D(_MainTex, i.uv).g; return _Thresh < 0 ? g : (g > _Thresh ? 1 : 0); }
   ENDCG
  }
  Pass {
   Blend One One
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   float4 frag (v2f_img i) : SV_Target { return tex2D(_MainTex, i.uv).r * _Scale; }
   ENDCG
  }
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   #pragma target 3.5
   float4 frag (v2f_img i) : SV_Target {
    float4 c = _QColor.SampleLevel(sampler_point_clamp, i.uv, 0);
    float4 q = _QRad.SampleLevel(sampler_point_clamp, i.uv, 0);
    float near = q.g;
    float thick = _Thick.SampleLevel(sampler_point_clamp, i.uv, 0).r;
    float gate = smoothstep(0, 1, saturate((q.r - _ThinNear) / 2));
    float tn = near * (1 - thick) * gate, th = near - tn;
    // this band's share of the point, by its radius (the bands' hats sum to one)
    float rr = q.r;
    float wb = rr <= _BandHat.y ? (_BandHat.x < 0 ? 1 : saturate((rr - _BandHat.x) / (_BandHat.y - _BandHat.x)))
     : (_BandHat.z > 1e5 ? 1 : saturate((_BandHat.z - rr) / (_BandHat.z - _BandHat.y)));
    th *= wb;
    float w = near * (q.r / _DefocusLens.w * q.r / _DefocusLens.w + 0.02);
    float enc = max(0, _Closed.SampleLevel(sampler_point_clamp, i.uv, 0).r - near);
    // About the aiming point (the frame's middle) the gaps are left open: a sight's window, what one aims through,
    // shows the scene as it is.
    float aim = length((i.uv - 0.5) * float2(_Aspect, 1));
    enc *= smoothstep(0.06, 0.09, aim);
    if (_Which < 0.5) return float4(c.rgb * th * w, th * w);
    if (_Which < 1.5) return float4(c.rgb * tn * w, tn * w);
    return float4(th + (_EncIn > 0.5 ? enc : 0), tn, 0, 0);
   }
   ENDCG
  }
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   #pragma target 3.5
   float4 frag (v2f_img i) : SV_Target {
    float2 d = _Step * _MainTex_TexelSize.xy;
    if (!InRegion(i.uv))
     return 0;
    float4 sum = tex2Dlod(_MainTex, float4(i.uv, 0, 0));
    float total = 1;
    float reach = min(3 * _Sigma, 48);
    for (int k = 1; k <= 48; k++) {
     if (k > reach) break;
     float w = exp(-k * k / (2 * _Sigma * _Sigma));
     sum += (tex2Dlod(_MainTex, float4(i.uv + d * k, 0, 0)) + tex2Dlod(_MainTex, float4(i.uv - d * k, 0, 0))) * w;
     total += 2 * w;
    }
    return sum / total;
   }
   ENDCG
  }
  Pass {
   Blend One One
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   float4 frag (v2f_img i) : SV_Target { return tex2D(_MainTex, i.uv); }
   ENDCG
  }
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   Texture2D _Prev;
   float4 frag (v2f_img i) : SV_Target {
    return 0.5 * (tex2D(_MainTex, i.uv) + _Prev.SampleLevel(sampler_linear_clamp, i.uv, 0));
   }
   ENDCG
  }
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   Texture2D _History;
   float _Take;
   float4 _Tol;
   float4 frag (v2f_img i) : SV_Target {
    float2 t = _MainTex_TexelSize.xy;
    float4 now = tex2D(_MainTex, i.uv), lo = now, hi = now;
    for (int y = -1; y <= 1; y++)
     for (int x = -1; x <= 1; x++) {
      float4 c = tex2D(_MainTex, i.uv + float2(x, y) * t);
      lo = min(lo, c);
      hi = max(hi, c);
     }
    // held within this frame's three by three, and nearer still: no further from this frame's own than the jitter moves
    // it (_Tol); held by the three by three alone, a thin part's blur trailed it as it swayed (the three by three
    // has the part and what is about it both)
    float4 kept = clamp(_History.SampleLevel(sampler_linear_clamp, i.uv, 0), max(lo, now - _Tol), min(hi, now + _Tol));
    return lerp(kept, now, _Take);
   }
   ENDCG
  }
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   #pragma target 3.5
   float4 frag (v2f_img i) : SV_Target {
    float m = 0;
    for (int y = 0; y < 4; y++)
     for (int x = 0; x < 4; x++) {
      float2 uv = i.uv + (float2(x, y) - 1.5) * 0.25 * _RegionTexel;
      m = max(m, max(_GlassA.SampleLevel(sampler_linear_clamp, uv, 0).r, _GlassB.SampleLevel(sampler_linear_clamp, uv, 0).r));
     }
    return m > 0.02 ? 1 : 0;
   }
   ENDCG
  }
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   #pragma target 3.5
   // Drawn at the depth's own size: each texel at its centre. Away from the eyepieces (the region spread well past
   // where pass 10 reads) far off, nothing near.
   float4 frag (v2f_img i) : SV_Target {
    float2 du = (floor(i.uv * _DepthSize.xy) + 0.5) * _DepthSize.zw;
    if (!InRegion(du - _DepthJitter.xy))
     return 1e6;
    return NearestZ(du);
   }
   ENDCG
  }
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   #pragma target 3.5
   sampler2D _Other;
   float4 frag (v2f_img i) : SV_Target { return float4(tex2D(_MainTex, i.uv).rgb - tex2D(_Other, i.uv).rgb, 1); }
   ENDCG
  }
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   #pragma target 3.5
   sampler2D _Other;
   float4 frag (v2f_img i) : SV_Target {
    float4 o = tex2D(_Other, i.uv);
    return float4(max(tex2D(_MainTex, i.uv).rgb + o.rgb, 0), o.a);
   }
   ENDCG
  }
  // Pass 23: the tube's picture, its grain eased where the frame was blurred (_MaskB): the filter's noise, one pixel fine,
  // made a blurred thing look textured and its edge hard (NvgObjective.shader, pass 7).
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   #pragma target 3.5
   float4 frag (v2f_img i) : SV_Target {
    float4 picture = tex2Dlod(_MainTex, float4(i.uv, 0, 0));
    // (not in a magnified sight's lens: its picture is not blurred, and has the tube's grain as it is)
    float blurred = saturate(_MaskB.SampleLevel(sampler_linear_clamp, i.uv, 0).r) * (1 - ScopeShown(i.uv));
    if (blurred < 0.01)
     return picture;
    float3 soft = 0;
    for (int y = 0; y < 4; y++)
     for (int x = 0; x < 4; x++)
      soft += tex2Dlod(_MainTex, float4(i.uv + (float2(x, y) - 1.5) * _MainTex_TexelSize.xy, 0, 0)).rgb;
    return float4(lerp(picture.rgb, soft / 16, blurred), picture.a);
   }
   ENDCG
  }
 }
}
