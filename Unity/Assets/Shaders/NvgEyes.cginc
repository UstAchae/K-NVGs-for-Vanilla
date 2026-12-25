// Shared by NvgBinocular.shader and NvgGlow.shader: one eye's view of the eyepieces at a pixel of the main frame.
#include "UnityCG.cginc"
sampler2D _MainTex, _NightVision, _Fused, _LeftEye, _RightEye, _LeftLens, _RightLens, _LeftGlass, _RightGlass, _Glow;
float4 _MainTex_TexelSize;
float4x4 _NightVisionVP;          // the main camera's view-projection (not jittered)
float4x4 _EyeInvVP0, _EyeInvVP1;  // each eye's half view, normalised device coordinates to world directions (its view turned, not moved)
float4 _EyePos0, _EyePos1;         // xyz each eye (world); w how strongly it sees the eyepieces' distortion
float4 _TubeAxis0, _TubeAxis1, _TubeAxis2, _TubeAxis3;   // where each tube looks (world)
float4 _TubeField;                // x cosine of the field's half angle, y of where it starts to fade
float4 _TubeFused;                // 1 for each tube that shows _Fused (another mod's picture laid into the tube's) instead of _NightVision
float4 _Power;                    // z frame
float4 _TubePower, _TubeMottle;   // each tube's output (0 off, 1 on), and how mottled while it settles
float _Overscan;                  // how far past the split each eye's view reaches, as a share of the frame
float _Split;                     // where across the frame the left eye's view gives way to the right's (0.5 with the camera between the eyes)
float4 _EyeSpan;                  // x the left eye's view's share of the frame's width, y the right's (1: the whole frame)
float4 _Lamp;                     // x the lenses' brightness, y the glow's, z the eyepieces' distortion, w the field angle it is given at (rad)
float _Mode;
float _LensClear;                 // 1: the lenses' own surface (its reflections, its highlights) left out over their picture

float4 _FusedRect;                // the other mod's picture (EyepieceFusion): xy its centre, zw its half width and height (uv); z 0: none
float _FusedShare;                // how far that rectangle shows in every lens (1 the eyepieces one round field; 0 apart: only in its own tubes)
// Each eye's lines of sight turned so that the middle of its eyepiece's glass looks along its tube's axis (added to the
// line, which is then made a unit again): the eye on its tube's axis, as an eye at an eyepiece is. Zero while the two
// eyepieces stand as one round field on the screen (the lines as the screen has them: the two halves are one picture);
// in full once they stand apart, each then showing its tube's whole field about its own middle.
float4 _EyeAim0, _EyeAim1;

float3 nightVision (float3 ray, float fused) {
 float4 c = mul(_NightVisionVP, float4(ray, 0));
 float2 uv = c.xy / c.w * 0.5 + 0.5;
 float inside = step(0, c.w) * step(0, uv.x) * step(uv.x, 1) * step(0, uv.y) * step(uv.y, 1);
 float3 tube = tex2D(_NightVision, uv).rgb;
 // Within the fused picture's rectangle, it whatever lens is looked through: one whole rectangle, not cut where the
 // left eye's view takes over or at the edge of the right lens.
 float inRect = _FusedRect.z > 0 ? step(abs(uv.x - _FusedRect.x), _FusedRect.z) * step(abs(uv.y - _FusedRect.y), _FusedRect.w) : 0;
 float share = max(step(0.5, fused), inRect * _FusedShare);
 if (share > 0) tube = lerp(tube, tex2D(_Fused, uv).rgb, share);
 return tube * inside;
}

// A device whose picture is a screen behind its eyepieces, not a tube's cone (the T-7's): the field a rectangle about
// the axis, level with the camera. _TubeRect: x, y the tangents of its half width and half height, z how far inside
// its edge (in tangent) it starts to fade; x 0: a cone (_TubeField). _TubeUp: the camera's up (world).
float4 _TubeRect, _TubeUp;
float tubeField (float3 ray, float3 axis) {
 if (_TubeRect.x <= 0) return smoothstep(_TubeField.x, _TubeField.y, dot(ray, axis));
 float along = dot(ray, axis);
 if (along <= 1e-4) return 0;
 float3 up = normalize(_TubeUp.xyz - axis * dot(_TubeUp.xyz, axis));
 float3 right = cross(up, axis);
 float2 at = abs(float2(dot(ray, right), dot(ray, up))) / along;
 float2 edge = 1 - smoothstep(_TubeRect.xy - _TubeRect.z, _TubeRect.xy, at);
 return edge.x * edge.y;
}
float field (float3 ray, float4 axis) { return tubeField(ray, axis.xyz); }

// A screen's very edge (NightVisionThermalScreen.cs): the deep blue the eyepiece's glass draws out of its white.
float _ScreenOn;
float2 screenAt (float3 ray, float3 axis) {   // where on the screen, -1 to 1 each way
 float3 up = normalize(_TubeUp.xyz - axis * dot(_TubeUp.xyz, axis));
 return float2(dot(ray, cross(up, axis)), dot(ray, up)) / max(dot(ray, axis), 1e-4) / _TubeRect.xy;
}
float3 onScreen (float3 picture, float3 ray, float3 axis) {
 if (_ScreenOn < 0.5 || _TubeRect.x <= 0) return picture;
 float2 left = 1 - saturate(abs(screenAt(ray, axis)));
 float inner = smoothstep(0.022, 0.045, min(left.x, left.y));
 return lerp(dot(picture, float3(0.3, 0.6, 0.1)) * float3(0.02, 0.08, 1), picture, inner);
}

// The screen's digital zoom: what lies about its axis drawn out _ScreenZoom times, the screen itself as large as before.
float _ScreenZoom;
float3 zoomed (float3 ray, float3 axis) {
 float along = dot(ray, axis);
 if (_ScreenOn < 0.5 || _ScreenZoom <= 1 || _TubeRect.x <= 0 || along <= 1e-4) return ray;
 return normalize(axis + (ray / along - axis) / _ScreenZoom);
}

// What is written on the screens: at its own place on the screen, whatever of the screen each eye's glass shows.
sampler2D _ScreenMarks;
float4 _ScreenAxis0, _ScreenAxis1;
float4 markOf (float2 uv, bool right) {
 float span = right ? _EyeSpan.y : _EyeSpan.x;
 float2 local = float2((uv.x - (right ? 1 - span : 0)) / span, uv.y);
 if (local.x < 0 || local.x > 1) return 0;
 float4 far = mul(right ? _EyeInvVP1 : _EyeInvVP0, float4(local * 2 - 1, 1, 1));
 float3 ray = normalize(far.xyz / far.w), axis = right ? _ScreenAxis1.xyz : _ScreenAxis0.xyz;
 if (dot(ray, axis) <= 1e-4) return 0;
 float4 mark = tex2Dlod(_ScreenMarks, float4(screenAt(ray, axis) * 0.5 + 0.5, 0, 0));
 float4 lens = right ? tex2Dlod(_RightLens, float4(local, 0, 0)) : tex2Dlod(_LeftLens, float4(local, 0, 0));
 mark.a *= 0.9 * saturate(dot(lens * _TubePower, 1));
 return mark;
}
float3 withMarks (float2 uv, float4 light) {
 if (_ScreenOn < 0.5 || _TubeRect.x <= 0 || light.w <= 0) return light.rgb;
 float4 a = markOf(uv, false), b = markOf(uv, true);
 float4 mark = a.a >= b.a ? a : b;
 return lerp(light.rgb, mark.rgb, mark.a * saturate(light.w));
}

// An eyepiece's pincushion distortion: its magnification grows toward the edge of its field, so a line of sight that
// far off the tube's axis looks out a little nearer to it, and what lies there is drawn out larger. It shows the
// more the further back the eye stands (strength).
float3 through_eyepiece (float3 ray, float4 axis, float strength) {
 float c = clamp(dot(ray, axis.xyz), -1, 1);
 float3 across = ray - axis.xyz * c;
 float s = length(across);
 if (s < 1e-5) return ray;
 // (atan2, not acos: near the axis c rounds to 1 in single precision, which put every line of sight within a pixel
 // of it on the axis and jittered the next few: a small clear spot at the middle of each tube, 1.9.28.)
 float angle = atan2(s, c), t = angle / _Lamp.w;
 float seen = angle * (1 - _Lamp.z * strength * t * t);
 return axis.xyz * cos(seen) + across / s * sin(seen);
}

float hash (float2 p) { return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453); }
float blotches (float2 uv) {
 float2 cell = uv * float2(9, 5) + _Power.z * 0.37;
 float2 i = floor(cell), f = frac(cell);
 f = f * f * (3 - 2 * f);
 return lerp(lerp(hash(i), hash(i + float2(1, 0)), f.x), lerp(hash(i + float2(0, 1)), hash(i + 1), f.x), f.y);
}

// One eye's view at a pixel of the main frame: the device it drew, and the light reaching it through the lenses (its
// w how much of the pixel a lens lets light through, less toward the edge of the tube's field); cover how much of the
// pixel the lenses' glass covers (its own map: the glass whether or not light reaches it through the exit pupil).
// Each eye's view reaches a little past the split (_Overscan), so the two can be blended there.
void eyeSide (float2 uv, bool right, out float4 eye, out float4 light, out float cover, out float dark) {
 float span = right ? _EyeSpan.y : _EyeSpan.x;
 float2 local = float2((uv.x - (right ? 1 - span : 0)) / span, uv.y);
 eye = right ? tex2D(_RightEye, local) : tex2D(_LeftEye, local);
 float4 far = mul(right ? _EyeInvVP1 : _EyeInvVP0, float4(local * 2 - 1, 1, 1));
 float3 ray = normalize(normalize(far.xyz / far.w) + (right ? _EyeAim1.xyz : _EyeAim0.xyz));
 float4 lens = right ? tex2D(_RightLens, local) : tex2D(_LeftLens, local);
 float4 open = lens * float4(field(ray, _TubeAxis0), field(ray, _TubeAxis1), field(ray, _TubeAxis2), field(ray, _TubeAxis3));
 float4 through = open * _TubePower * lerp(1, 0.35 + 0.9 * blotches(uv), _TubeMottle);
 float strength = right ? _EyePos1.w : _EyePos0.w;
 float3 picture = 0;
 if (through.x > 0) picture += through.x * onScreen(nightVision(zoomed(through_eyepiece(ray, _TubeAxis0, strength), _TubeAxis0.xyz), _TubeFused.x), ray, _TubeAxis0.xyz);
 if (through.y > 0) picture += through.y * onScreen(nightVision(zoomed(through_eyepiece(ray, _TubeAxis1, strength), _TubeAxis1.xyz), _TubeFused.y), ray, _TubeAxis1.xyz);
 if (through.z > 0) picture += through.z * onScreen(nightVision(zoomed(through_eyepiece(ray, _TubeAxis2, strength), _TubeAxis2.xyz), _TubeFused.z), ray, _TubeAxis2.xyz);
 if (through.w > 0) picture += through.w * onScreen(nightVision(zoomed(through_eyepiece(ray, _TubeAxis3, strength), _TubeAxis3.xyz), _TubeFused.w), ray, _TubeAxis3.xyz);
 light = float4(picture / max(dot(open, 1), 1), saturate(dot(open, 1)));
 float4 glass = right ? tex2D(_RightGlass, local) : tex2D(_LeftGlass, local);
 cover = smoothstep(0, 0.02, glass.r);
 // The light the glass would let through with the eye on the exit pupil (g): what is missing of it is the glass gone
 // dark, the eye off the pupil or looking too far off the tube's axis.
 dark = saturate(glass.g - light.w);
}

// This pixel's eye: the left eye's on the left half, the right eye's on the right, eased from one to the other across
// the strip in the middle that both views reach, so the two eyes' slightly different views leave no crease there.
void eyeAt (float2 uv, out float4 eye, out float4 light, out float cover, out float dark) {
 float toRight = smoothstep(_Split - _Overscan * 0.5, _Split + _Overscan * 0.5, uv.x);
 if (toRight <= 0) { eyeSide(uv, false, eye, light, cover, dark); return; }
 if (toRight >= 1) { eyeSide(uv, true, eye, light, cover, dark); return; }
 float4 leftEye, rightEye; float4 leftLight, rightLight; float leftCover, rightCover, leftDark, rightDark;
 eyeSide(uv, false, leftEye, leftLight, leftCover, leftDark);
 eyeSide(uv, true, rightEye, rightLight, rightCover, rightDark);
 // (The mask not eased from one to the other: what stands before one eye alone lay half seen over the other's view, a dark band down
 // the middle of the frame. It changes over on the line, as K-3PS-C's goggles do.)
 eye = uv.x < _Split ? leftEye : rightEye;
 // Where the lenses' pictures meet, neither gives way to dark: a lens the other eye has nothing of counts for nothing, each shows by
 // how much light it has, and at the line's middle the brighter sets how bright it is. So no place shows where the two lenses cross.
 float a = leftLight.w * (1 - toRight), b = rightLight.w * toRight;
 if (a + b <= 0) {
  light = lerp(leftLight, rightLight, toRight);
  cover = lerp(leftCover, rightCover, toRight);
  dark = lerp(leftDark, rightDark, toRight);
  return;
 }
 float weighted = (a * leftLight.w + b * rightLight.w) / (a + b);
 float shown = lerp(weighted, max(leftLight.w, rightLight.w), 4 * toRight * (1 - toRight));
 light = float4(((1 - toRight) * leftLight.rgb + toRight * rightLight.rgb) / (a + b) * shown, shown);
 cover = max(leftCover, rightCover);
 dark = min(leftDark, rightDark);
}

void eyeAt (float2 uv, out float4 eye, out float4 light, out float cover) {
 float dark;
 eyeAt(uv, eye, light, cover, dark);
}
