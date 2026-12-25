// The T-7's screens (NightVisionThermalScreen.cs): what the goggles' own picture (the game's heat, its two passes
// done, untouched) looks like on the display behind the eyepieces. The display alone: no heat is worked out here.
// 0: the picture's brightness and its square, over the part of it the screen shows, into a small square with mips.
// 1: their mean and their spread (its last mip) eased into the ones kept over frames.
// 2: the picture as the screen shows it: its mean brought to the screen's middle, its spread widened by at most
//    _Screen.y, pressed softly into black and white; white hot or black hot; the screen's own cool white.
// 3, 4, 5: the motion of the band the game's thermal draws about what is near (NightVisionEyepieces.ThermalEdgeMotion):
//    3 the nearest depth along the row and how far off, 4 the nearest over the rows of those and the motion there, 5 put back; about
//    people who move (NightVisionThermalPeople.cs) with the upscaler told to forget where something nearer has just left,
//    and where a person moves and their motion says not. 6 this frame's distances, and the motion given, for the next.
// 7: a person who moves, drawn by their own renderers against the scene's depth (their pixels exactly: the mask passes 5
//    and 6 read).
// 12: the 16-bit picture through the game's fixed curve, its own steps evened (see the pass).
// 15, 16: the plane and the signal flares, hot however far (see the passes).
// 13, 14: what the upscaler left of something that has gone, taken out (see the passes).
// 9, 10, 11: the broad brightness put back under the upscaler (see the passes).
// 8: the picture followed in time, as the fusion's full heat follows its own: last frame's picture fetched from where the
//    game's motion says this point was, held within this frame's 3 x 3 neighbourhood, blended in. The upscaler's own
//    history keeps the sub-pixel detail of the leaves and the grass, which comes and goes as the head sways (it
//    flickered all over the trees and the grass in the user's video, 2026-12-22); followed here it holds still.
Shader "KNvgsVanilla/ThermalScreen" {
 Properties { _MainTex ("picture", 2D) = "black" {} }
 CGINCLUDE
 #include "UnityCG.cginc"
 sampler2D _MainTex, _ScreenLevel;
 float4 _ScreenArea;   // xy half the part of the picture the screen shows (uv, about its middle)
 float4 _Screen;       // x the middle its mean is brought to, y the most its contrast is widened, z the spread aimed for, w 1 black hot
 float4 _ScreenTint;   // rgb the screen's white (as seen), w 1 with the game in linear colour
 float _ScreenEase;
 float3 seen (float3 c) { c = saturate(c); return _ScreenTint.w > 0.5 ? LinearToGammaSpace(c) : c; }
 float bright (float2 uv) { return dot(seen(tex2Dlod(_MainTex, float4(uv, 0, 0)).rgb), float3(0.299, 0.587, 0.114)); }
 // The T-7's heat (its 16-bit picture's brightness) laid out for the measured curve (passes 12-14): 0.1 to 1.6, by its log.
 float heatT (float l) { return saturate((log2(max(l, 1e-4)) + 3.321928) * 0.25); }
 // Noise of one step, new each frame (-1 to 1, triangular).
 float stepNoise (float2 uv) {
  float2 p = uv * _ScreenParams.xy + frac(_Time.y * float2(37.1, 91.7)) * 517;
  return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453) + frac(sin(dot(p, float2(39.346, 11.135))) * 24634.6345) - 1;
 }
 float4 _ScreenFixed;   // x the mean, y the contrast it is shown at, z 1 for these (2.0.86: no following of the scene)
 ENDCG
 SubShader {
  Cull Off ZWrite Off ZTest Always
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   #pragma target 3.0
   float4 frag (v2f_img i) : SV_Target {
    float2 at = 0.5 + (i.uv * 2 - 1) * _ScreenArea.xy, o = _ScreenArea.xy / 128;
    float a = bright(at + float2(-o.x, -o.y)), b = bright(at + float2(o.x, -o.y)), c = bright(at + float2(-o.x, o.y)), d = bright(at + o);
    return float4((a + b + c + d) * 0.25, (a * a + b * b + c * c + d * d) * 0.25, 0, 1);
   }
   ENDCG
  }
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   #pragma target 3.0
   float4 frag (v2f_img i) : SV_Target {
    float4 now = tex2Dlod(_MainTex, float4(0.5, 0.5, 0, 6));
    now.g = sqrt(max(now.g - now.r * now.r, 1e-6));   // (the spread itself: eased as its square it took twice as long to come down)
    if (_ScreenEase >= 1) return now;
    return lerp(tex2Dlod(_ScreenLevel, float4(0.5, 0.5, 0, 0)), now, _ScreenEase);
   }
   ENDCG
  }
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   #pragma target 3.0
   float4 frag (v2f_img i) : SV_Target {
    float2 level = tex2Dlod(_ScreenLevel, float4(0.5, 0.5, 0, 0)).rg;
    float gain = clamp(_Screen.z / max(level.g, 1e-3), 1, _Screen.y);
    // (2.0.86: at fixed levels, as the game's own picture is; brought to the scene's mean it grew dark looking at the
    //  dark and light at the light, a second behind: "改成固定", the user, 2026-12-22)
    if (_ScreenFixed.z > 0.5) { level.r = _ScreenFixed.x; gain = _ScreenFixed.y; }
    float l = _Screen.x + (bright(i.uv) - level.r) * gain;
    l = saturate(0.5 + 0.5 * tanh((l - 0.5) * 2) / tanh(1.0));
    if (_Screen.w > 0.5) l = 1 - l;
    float3 c = l * lerp(_ScreenTint.rgb, 1, l * l * 0.6);
    // (a step of the display's 8 bits spread over noise, so that what is near plain makes no lines either)
    c = saturate(c + stepNoise(i.uv) / 255);
    return float4(_ScreenTint.w > 0.5 ? GammaToLinearSpace(c) : c, 1);
   }
   ENDCG
  }
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   #pragma target 4.5
   Texture2D<float> _CameraDepthTexture;
   #define REACH 5
   float2 frag (v2f_img i) : SV_Target {
    int2 at = i.pos.xy, size;
    _CameraDepthTexture.GetDimensions(size.x, size.y);
    float own = _CameraDepthTexture.Load(int3(at, 0)), best = own, off = 0;
    [unroll] for (int x = -REACH; x <= REACH; x++) {
     float d = _CameraDepthTexture.Load(int3(clamp(at.x + x, 0, size.x - 1), at.y, 0));
     if (d > best) { best = d; off = x; }
    }
    return float2(best, off);
   }
   ENDCG
  }
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   #pragma target 4.5
   Texture2D<float> _CameraDepthTexture;
   Texture2D<float2> _ThermalNearRow, _CameraMotionVectorsTexture;
   #define REACH 5
   #define NEARER 1.5   // (the depth runs the other way about: so many times as near)
   float2 frag (v2f_img i) : SV_Target {
    int2 at = i.pos.xy, size, to = 0;
    _CameraDepthTexture.GetDimensions(size.x, size.y);
    float own = _CameraDepthTexture.Load(int3(at, 0)), best = own;
    [unroll] for (int y = -REACH; y <= REACH; y++) {
     float2 d = _ThermalNearRow.Load(int3(at.x, clamp(at.y + y, 0, size.y - 1), 0));
     if (d.x > best) { best = d.x; to = int2(round(d.y), y); }
    }
    if (best < own * NEARER) to = 0;
    return _CameraMotionVectorsTexture.Load(int3(clamp(at + to, 0, size - 1), 0));
   }
   ENDCG
  }
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   #pragma target 4.5
   Texture2D<float> _CameraDepthTexture;
   Texture2D<float2> _ThermalNearMotion;
   Texture2D<float4> _PeopleWas;
   Texture2D<float> _PeopleMask;
   float _PeopleCount;
   float4 _PeopleFeet[8], _PeopleHeads[8];   // in the camera's frame (x right, y up, z ahead); w of the feet: pixels moved this frame
   float2 _PeopleTan;
   float _PeopleReach;   // pixels about a person that still count as them
   float4x4 _PeopleThen;
   // how far a point is from a person's axis, and how far up it
   float axis (float3 p, int k, out float up) {
    float3 a = _PeopleFeet[k].xyz, d = _PeopleHeads[k].xyz - a;
    up = dot(p - a, d) / max(dot(d, d), 1e-4);
    return length(p - a - d * saturate(up));
   }
   float4 frag (v2f_img i) : SV_Target {
    int2 at = i.pos.xy, size;
    float2 m = _ThermalNearMotion.Load(int3(at, 0));
    if (_PeopleCount < 0.5) return float4(m, 0, 1);
    _CameraDepthTexture.GetDimensions(size.x, size.y);
    float2 uv = (at + 0.5) / size, ray = (uv * 2 - 1) * _PeopleTan;
    // only where the ray passes someone
    bool about = false;
    int k;
    float up;
    for (k = 0; k < (int)_PeopleCount; k++) {
     float z = max((_PeopleFeet[k].z + _PeopleHeads[k].z) * 0.5, 0.1);
     about = about || axis(float3(ray, 1) * z, k, up) < 1.6;
    }
    if (!about) return float4(m, 0, 1);
    float z = LinearEyeDepth(_CameraDepthTexture.Load(int3(at, 0)));
    int2 then = int2(floor((uv - m) * size));
    // (only what was a moving person last frame (pass 6, a) can have left: the grass at their feet, stirring, came and went
    // nearer every frame, and was forgotten every frame: it flickered about people in the T-7, the user's video, 2026-12-22)
    float now = 1e6, was = 1e6;
    [unroll] for (int y = -4; y <= 4; y += 2)
     [unroll] for (int x = -4; x <= 4; x += 2) {
      int2 o = int2(float2(x, y) * _PeopleReach * 0.25);
      now = min(now, LinearEyeDepth(_CameraDepthTexture.Load(int3(clamp(at + o, 0, size - 1), 0))));
      float4 w = _PeopleWas.Load(int3(clamp(then + o, 0, size - 1), 0));
      was = w.a > 0.5 ? min(was, w.r) : was;
     }
    // (what slopes away moves its nearest by part of a pixel with the camera's jitter)
    bool left = was < now - 0.06 - 0.002 * now - 0.3 * max(z - now, 0) * (z - now < 1), gone = false, still = false;
    float3 p = float3(ray, 1) * z, q = float3(ray, 1) * was;
    float4 c = mul(_PeopleThen, float4(p, 1));
    float2 stood = uv - (c.xy / max(c.w, 1e-4) * 0.5 + 0.5);   // the motion of what stands still there
    bool same = length((m - stood) * size) < 0.12;
    // (on the person: their own pixels, not a column about them; the grass at their feet, stirring, moved on its own and
    // was taken for them, forgotten every frame: it flickered about people in the T-7, the user's video, 2026-12-22)
    bool mine = _PeopleMask.Load(int3(at, 0)) > 0.5;
    for (k = 0; k < (int)_PeopleCount; k++) {
     gone = gone || left && axis(q, k, up) < 1.2;
     still = still || _PeopleFeet[k].w > 0.5 && same && mine;
    }
    return float4(gone || still ? float2(4, 4) : m, 0, 1);
   }
   ENDCG
  }
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   #pragma target 4.5
   Texture2D<float> _CameraDepthTexture;
   Texture2D<float2> _ThermalNearMotion;
   Texture2D<float> _PeopleMask;
   // a: 1 where a person who moves is: their own pixels (pass 7)
   float4 frag (v2f_img i) : SV_Target {
    int3 at = int3(i.pos.xy, 0);
    int2 size;
    _CameraDepthTexture.GetDimensions(size.x, size.y);
    float z = LinearEyeDepth(_CameraDepthTexture.Load(at));
    float2 m = _ThermalNearMotion.Load(at);
    return float4(z, m, _PeopleMask.Load(at) > 0.5 ? 1 : 0);
   }
   ENDCG
  }
  Pass {
   CGPROGRAM
   #pragma vertex vmark
   #pragma fragment frag
   #pragma target 4.5
   Texture2D<float> _CameraDepthTexture;
   struct v7 { float4 pos : SV_POSITION; float eye : TEXCOORD0; };
   v7 vmark (float4 vertex : POSITION) {
    v7 o;
    o.pos = UnityObjectToClipPos(vertex);
    o.eye = -UnityObjectToViewPos(vertex.xyz).z;
    return o;
   }
   // only where they are what is seen there: not their far side, not behind the grass in front of them
   float frag (v7 i) : SV_Target {
    float z = LinearEyeDepth(_CameraDepthTexture.Load(int3(i.pos.xy, 0)));
    clip(z * 1.02 + 0.05 - i.eye);
    return 1;
   }
   ENDCG
  }
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   #pragma target 4.5
   sampler2D _ScreenHistory;
   float4 _MainTex_TexelSize, _ScreenHistory_TexelSize;
   Texture2D<float2> _ScreenMotion;
   SamplerState sampler_point_clamp;
   Texture2D<float> _CameraDepthTexture, _PeopleMask;
   float4x4 _PeopleThen;
   float2 _PeopleTan;
   float _ScreenHistoryOn, _ScreenNew, _ScreenSoft;   // _ScreenSoft: the gaussian's sigma (screen pixels), 0 none
   // (Catmull-Rom, five taps: fetched bilinearly over and over, the history would go soft as the head sways)
   float3 history (float2 uv) {
    float2 size = _ScreenHistory_TexelSize.zw, p = uv * size, p1 = floor(p - 0.5) + 0.5, f = p - p1;
    float2 w0 = f * (-0.5 + f * (1.0 - 0.5 * f)), w1 = 1.0 + f * f * (-2.5 + 1.5 * f), w2 = f * (0.5 + f * (2.0 - 1.5 * f)), w3 = f * f * (-0.5 + 0.5 * f);
    float2 w12 = w1 + w2, p12 = (p1 + w2 / w12) / size, p0 = (p1 - 1.0) / size, p3 = (p1 + 2.0) / size;
    float4 w = float4(w12.x * w0.y, w0.x * w12.y, w3.x * w12.y, w12.x * w3.y);
    float mid = w12.x * w12.y;
    return (tex2Dlod(_ScreenHistory, float4(p12.x, p0.y, 0, 0)).rgb * w.x + tex2Dlod(_ScreenHistory, float4(p0.x, p12.y, 0, 0)).rgb * w.y
     + tex2Dlod(_ScreenHistory, float4(p12, 0, 0)).rgb * mid + tex2Dlod(_ScreenHistory, float4(p3.x, p12.y, 0, 0)).rgb * w.z
     + tex2Dlod(_ScreenHistory, float4(p12.x, p3.y, 0, 0)).rgb * w.w) / (w.x + w.y + w.z + w.w + mid);
   }
   float4 frag (v2f_img i) : SV_Target {
    float4 c = tex2Dlod(_MainTex, float4(i.uv, 0, 0));
    // first softened a little, as the fusion's heat is before it is followed: the finest detail, under a pixel, is what
    // comes and goes as the head sways, and following alone held only a third of it back
    float3 lo = c.rgb, hi = c.rgb, soft = 0;
    float k = 0;
    [unroll] for (int y = -1; y <= 1; y++)
     [unroll] for (int x = -1; x <= 1; x++) {
      float3 v = tex2Dlod(_MainTex, float4(i.uv + float2(x, y) * _MainTex_TexelSize.xy, 0, 0)).rgb;
      float w = _ScreenSoft > 0.01 ? exp(-(x * x + y * y) / (2.0 * _ScreenSoft * _ScreenSoft)) : (x == 0 && y == 0 ? 1.0 : 0.0);
      soft += v * w;
      k += w;
      lo = min(lo, v);
      hi = max(hi, v);
     }
    c.rgb = soft / k;
    if (_ScreenHistoryOn < 0.5) return c;
    // Where this point was last frame: the still world by the cameras themselves (this frame's and last frame's, as
    // the people step has them), as the fusion's full heat follows its heat; the game's motion only for a person who
    // moves and for what is held in the hands. (By the game's motion alone the following held back only part of the
    // flicker in the game, against twice as much on the user's recording followed by its measured sway: the sky and
    // the far trees are given no motion as the head turns.)
    int2 ds;
    _CameraDepthTexture.GetDimensions(ds.x, ds.y);
    int3 d = int3(min(int2(i.uv * ds), ds - 1), 0);
    float z = LinearEyeDepth(_CameraDepthTexture.Load(d));
    float2 m;
    if (_PeopleMask.Load(d) > 0.5 || z < 1.2)
     m = _ScreenMotion.SampleLevel(sampler_point_clamp, i.uv, 0);
    else {
     float3 p = float3((i.uv * 2 - 1) * _PeopleTan, 1) * z;
     float4 then = mul(_PeopleThen, float4(p, 1));
     m = i.uv - (then.xy / max(then.w, 1e-4) * 0.5 + 0.5);
    }
    float2 was = i.uv - m;
    if (any(was < 0) || any(was > 1) || any(abs(m) > 1)) return c;
    float3 h = clamp(history(was), lo, hi);
    return float4(lerp(h, c.rgb, _ScreenNew), c.a);
   }
   ENDCG
  }

  // 9: a quarter of the size, the picture's broad brightness: four taps of _MainTex about the point, the point moved
  //    back by this frame's jitter (_HaloJitter, in uv; 0 for what the upscaler made). 10: a gaussian along
  //    _HaloStep (uv), 9 taps a side, sigma 3 texels. 11: what the upscaler lost in the broad brightness (the halo
  //    about a bright tree, 2.0.79) added back: the scene's broad brightness less the upscaler's, added onto its picture.
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   float4 _HaloJitter;    // xy the jitter in uv, zw a pixel of the full picture in uv
   float4 frag(v2f_img i) : SV_Target
   {
    float2 at = i.uv - _HaloJitter.xy, d = _HaloJitter.zw;
    return 0.25 * (tex2D(_MainTex, at + float2(-d.x, -d.y)) + tex2D(_MainTex, at + float2(d.x, -d.y))
     + tex2D(_MainTex, at + float2(-d.x, d.y)) + tex2D(_MainTex, at + float2(d.x, d.y)));
   }
   ENDCG
  }
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   float4 _HaloStep;
   float4 frag(v2f_img i) : SV_Target
   {
    float4 s = 0; float w = 0;
    [unroll] for (int k = -9; k <= 9; k++)
    {
     float g = exp(-k * k / 18.0);
     s += g * tex2D(_MainTex, i.uv + k * _HaloStep.xy); w += g;
    }
    return s / w;
   }
   ENDCG
  }
  Pass {
   Blend One One
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   sampler2D _HaloScene, _HaloMade;
   float4 frag(v2f_img i) : SV_Target
   {
    return float4((tex2D(_HaloScene, i.uv) - tex2D(_HaloMade, i.uv)).rgb, 0);
   }
   ENDCG
  }

  // 12: the T-7's own picture before the game's tone mapping (16-bit; _MainTex) through the game's fixed curve
  //     (NightVisionThermalHdr.cs), in place of the 8-bit frame, before the goggles' own steps.
  Pass {
   // 12: the 16-bit picture through the game's curve (_ScreenCurve, fixed): the 8-bit frame's own brightness, without its steps.
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   #pragma target 3.0
   sampler2D _ScreenCurve;
   float _ThermalDde;          // the detail enhancement: 1 on, 0 off (F12, T-7 细节增强)
   float4 _MainTex_TexelSize;
   float heatAt (float2 uv) { return dot(tex2Dlod(_MainTex, float4(uv, 0, 0)).rgb, float3(0.299, 0.587, 0.114)); }
   float4 frag (v2f_img i) : SV_Target {
    float l = heatAt(i.uv);
    // The game's own heat has steps too, about a 255th apart, a few dozen pixels wide, following the ground (in its
    // picture before the upscaler as well: the night capture 20261222-091051). Where twelve points about it, 7 to 14
    // pixels off, are all within 0.003 of it, it takes their mean: the steps go; an edge, a twig, a snowflake has a point
    // further off and stays as it is (offline on the captures: detail 1.00 of the picture's own, edges 0.99).
    float2 px = i.uv * _MainTex_TexelSize.zw;
    float h = frac(sin(dot(px, float2(12.9898, 78.233))) * 43758.5453);
    float sum = l, near = l, nearN = 1;
    bool even = true;
    [unroll] for (int k = 0; k < 12; k++) {
     float ang = (k + h) * 0.5235988, r = 14 * (0.5 + 0.5 * frac(k * 0.618 + h));
     float s = heatAt(i.uv + round(r * float2(cos(ang), sin(ang))) * _MainTex_TexelSize.xy);
     even = even && abs(s - l) < 0.003;
     sum += s;
     float w = abs(s - l) < 0.01 ? 1 : 0;
     near += s * w; nearN += w;
    }
    // Detail brought out as a thermal imager's own does (its DDE; the user's, 2026-12-22: "加细节增强", the grass as
    // the fusion's full heat shows it): what differs from the points about it by less than 0.01 (the grass, the bark;
    // not a tree against the sky, which would leave a dark rim) made 2.5 times as large, at most 0.006 either way.
    if (even) l = sum / 13;
    else l += 1.5 * _ThermalDde * clamp(l - near / nearN, -0.004, 0.004);
    // (its own 16-bit steps spread over one step of noise as well)
    l += stepNoise(i.uv) * exp2(floor(log2(max(l, 1e-4))) - 10);
    float3 c = tex2Dlod(_ScreenCurve, float4(heatT(l), 0.5, 0, 0)).r;
    return float4(_ScreenTint.w > 0.5 ? GammaToLinearSpace(c) : c, 1);
   }
   ENDCG
  }
  // 13: where something nearer stood a frame ago and has gone, the gun, a fence, a man: 1 there, going down over the next
  //     frames (w), with this frame's distances (x) and motion (yz) for the next.
  // 14: there, what the upscaler made held within what this frame has about that point. In a picture as flat as the heat it
  //     keeps what was there for some five frames, a trail of copies (the user's video, 2026-12-24; the same made offline
  //     with SPT 5.0.0's DLSS 310.9, the motion right). Told by its motion to forget, it doubled the gun instead.
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   #pragma target 4.5
   Texture2D<float> _CameraDepthTexture;
   Texture2D<float2> _CameraMotionVectorsTexture;
   Texture2D<float4> _GoneWas;
   float4 _Gone;   // x 1: last frame's are there; y what each frame takes off
   float4 frag (v2f_img i) : SV_Target {
    int2 at = i.pos.xy, size;
    _CameraDepthTexture.GetDimensions(size.x, size.y);
    float own = LinearEyeDepth(_CameraDepthTexture.Load(int3(at, 0))), now = own;
    float2 m = _CameraMotionVectorsTexture.Load(int3(at, 0)), before = (at + 0.5) / size - m;
    if (_Gone.x < 0.5 || any(before < 0) || any(before > 1)) return float4(own, m, 0);
    // (a point beside something near is its edge, not where it has left)
    [unroll] for (int y = -1; y <= 1; y++)
     [unroll] for (int x = -1; x <= 1; x++)
      now = min(now, LinearEyeDepth(_CameraDepthTexture.Load(int3(clamp(at + int2(x, y), 0, size - 1), 0))));
    float limit = now * 0.88 - 0.05, many = 0, fast = 0, close = 0, left = 0;
    int2 then = int2(floor(before * size));
    [unroll] for (int v = -4; v <= 4; v += 2)
     [unroll] for (int u = -4; u <= 4; u += 2) {
      float4 w = _GoneWas.Load(int3(clamp(then + int2(u, v), 0, size - 1), 0));
      bool nearer = w.x > 0 && w.x < limit;
      many += nearer;
      if (abs(u) <= 2 && abs(v) <= 2 && nearer) { close = 1; fast = max(fast, length((w.yz - m) * size)); }
     }
    [unroll] for (int q = -1; q <= 1; q++)
     [unroll] for (int p = -1; p <= 1; p++)
      left = max(left, _GoneWas.Load(int3(clamp(then + int2(p, q), 0, size - 1), 0)).w);
    // (what was only a few pixels wide and slow, grass and leaves stirring, at half: held within this frame's, not made of it
    // alone, or it would flicker)
    float gone = close * (many > 9.5 && fast > 1 || fast > 3 ? 1 : 0.5);
    return float4(own, m, max(gone, left - _Gone.y));
   }
   ENDCG
  }
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   #pragma target 4.5
   Texture2D _GoneInput;
   float4 _GoneJitter;   // xy how far this frame's picture is moved, in its pixels
   Texture2D<float4> _GoneWas;
   float4 frag (v2f_img i) : SV_Target {
    float4 made = tex2Dlod(_MainTex, float4(i.uv, 0, 0));
    int2 size;
    _GoneWas.GetDimensions(size.x, size.y);
    int2 at = int2(i.uv * size);
    float gone = _GoneWas.Load(int3(min(at, size - 1), 0)).w;
    if (gone <= 0) return made;
    float3 lo = 1e6, hi = -1e6, soft = 0;
    float2 on = i.uv * size - 0.5 + _GoneJitter.xy;
    float all = 0;
    [unroll] for (int y = -1; y <= 1; y++)
     [unroll] for (int x = -1; x <= 1; x++) {
      int2 p = clamp(at + int2(x, y), 0, size - 1);
      float3 c = _GoneInput.Load(int3(p, 0)).rgb;
      float2 off = p - on;
      float w = exp(-2.3 * dot(off, off));
      lo = min(lo, c); hi = max(hi, c);
      soft += c * w; all += w;
     }
    // at first mostly this frame's own picture there: what lay in the history is all of it of what has gone
    made.rgb = lerp(clamp(made.rgb, lo, hi), soft / all, 0.85 * saturate(gone * 3 - 1.5));
    return made;
   }
   ENDCG
  }
  // 15: something hot and far, the airdrop's plane, by its own renderers into the finished heat (values as the display's,
  //     the brighter kept): the game's thermal fades every heat by its distance, to a twentieth at 400 m, where it flies.
  // 16: a burning signal flare, a small flame that flickers, its hot air going up; the game leaves its particles out of the thermal.
  //     Both behind whatever stands nearer in the scene's depth.
  Pass {
   Blend One One BlendOp Max
   CGPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #pragma target 4.5
   Texture2D<float> _CameraDepthTexture;
   float4 _HotFrame;   // xy the picture's size, z how hot (0-1, as the display shows it)
   struct v2f { float4 pos : SV_POSITION; float far : TEXCOORD0; float up : TEXCOORD1; };
   v2f vert (appdata_base v) {
    v2f o;
    o.pos = UnityObjectToClipPos(v.vertex);
    o.far = o.pos.w;
    // (past the camera's far end still drawn: against the sky it is there to be seen)
    #if UNITY_REVERSED_Z
    o.pos.z = max(o.pos.z, 1e-7 * o.pos.w);
    #endif
    o.up = UnityObjectToWorldNormal(v.normal).y;
    return o;
   }
   float4 frag (v2f i) : SV_Target {
    uint2 size;
    _CameraDepthTexture.GetDimensions(size.x, size.y);
    float raw = _CameraDepthTexture.Load(int3(i.pos.xy / _HotFrame.xy * size, 0));
    if (raw > 0) clip(LinearEyeDepth(raw) * 1.01 + 0.5 - i.far);
    float c = _HotFrame.z * (0.95 - 0.05 * i.up);
    return float4(_ScreenTint.w > 0.5 ? GammaToLinearSpace(c) : c, 1);
   }
   ENDCG
  }
  Pass {
   Blend One One BlendOp Max
   CGPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #pragma target 4.5
   Texture2D<float> _CameraDepthTexture;
   float4 _HotFrame;
   float4 _HotSpot;    // xyz where it burns, w its strength
   float4 _HotSize;    // x its flame's half size, metres
   struct v2f { float4 pos : SV_POSITION; float2 at : TEXCOORD0; float far : TEXCOORD1; };
   float lattice (float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
   float noise (float2 p) {
    float2 i = floor(p), f = p - i;
    f = f * f * (3 - 2 * f);
    return lerp(lerp(lattice(i), lattice(i + float2(1, 0)), f.x), lerp(lattice(i + float2(0, 1)), lattice(i + 1), f.x), f.y);
   }
   v2f vert (uint id : SV_VertexID) {
    v2f o;
    float2 corner = float2(id == 1 || id == 2 || id == 4 ? 1 : -1, id == 2 || id == 4 || id == 5 ? 1 : -1);
    o.at = corner * 4;
    float3 side = UNITY_MATRIX_V[0].xyz, up = UNITY_MATRIX_V[1].xyz;
    o.pos = mul(UNITY_MATRIX_VP, float4(_HotSpot.xyz + (side * o.at.x + up * o.at.y) * _HotSize.x, 1));
    o.far = o.pos.w;
    #if UNITY_REVERSED_Z
    o.pos.z = max(o.pos.z, 1e-7 * o.pos.w);
    #endif
    return o;
   }
   float4 frag (v2f i) : SV_Target {
    uint2 size;
    _CameraDepthTexture.GetDimensions(size.x, size.y);
    float raw = _CameraDepthTexture.Load(int3(i.pos.xy / _HotFrame.xy * size, 0));
    if (raw > 0) clip(LinearEyeDepth(raw) * 1.01 + 0.5 - i.far);
    // which way up is on the picture: none looked at from right below
    float2 rise = float2(UNITY_MATRIX_V[0].y, UNITY_MATRIX_V[1].y), q = i.at;
    float t = fmod(_Time.y, 100);
    q -= rise * max(dot(q, rise), 0) * 0.55;
    float2 drift = -rise * t * 5;
    float rough = noise(q * 1.7 + drift + t * 1.3) * 0.65 + noise(q * 3.9 + drift * 2 - t * 2.1) * 0.35;
    float r = length(q) * (0.55 + 0.9 * rough) * (0.88 + 0.24 * noise(float2(t * 11, 3)));
    float c = _HotSpot.w * exp(-0.9 * r * r) * saturate(4 - length(i.at));
    return float4(_ScreenTint.w > 0.5 ? GammaToLinearSpace(c) : c, 1);
   }
   ENDCG
  }
 }
}
