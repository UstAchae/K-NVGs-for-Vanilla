// A laser as the game's own shaders draw it (Custom/LaserBeam, Custom/LaserPoint, read from its files) with its night vision
// on, for the light the tubes are given (EyepieceLasers.cs): the same width in the world, the same light along it, the same
// smoke in it. The one thing that is not theirs: narrower than a pixel it is drawn a pixel wide with that much less light,
// which is what the game's upscaler makes of it over many frames. The tubes' picture comes after the upscaler, and without
// that a beam was a broken hair.
// Drawn by DrawProcedural into a picture as large as the frame, against the camera's depth, which may be smaller and is
// jittered. 0: the beam. 1: the point where it falls.
Shader "KNvgsVanilla/Laser" {
 SubShader {
  Cull Off ZWrite Off ZTest Always Blend One One
  CGINCLUDE
  #include "UnityCG.cginc"
  Texture2D<float> _CameraDepthTexture;
  sampler2D _LaserTex;     // across the beam, and the point
  sampler3D _LaserSmoke;
  float4 _LaserFrom;       // the beam's start; w its light at the far end (4 at the start)
  float4 _LaserTo;         // the beam's end; w the noise's scale
  float4 _LaserPlace, _LaserAcross, _LaserUp;   // the point's middle, and from it to its quad's sides
  float4 _LaserColour;     // rgb the material's, by its night-vision factor; w the beam's half width (m), or the point's light
  float4 _LaserFrame;      // xy the picture's size in pixels, z the projection's m11, w the least half width in pixels
  float4 _LaserOut;        // x the most the filter makes something of, y what the picture takes for 1
  float4 _SightFrame, _SightMetres;   // as in NvgTube.shader, pass 11
  static const float2 corners[6] = { float2(0, -1), float2(0, 1), float2(1, 1), float2(0, -1), float2(1, 1), float2(1, -1) };

  // How much of what is `ahead` metres off is not hidden: the depth's four points about it.
  float seen (float2 at, float ahead, float leeway) {
   float2 uv = at * _SightFrame.xy + _SightFrame.zw, size;
   _CameraDepthTexture.GetDimensions(size.x, size.y);
   float2 cell = uv * size - 0.5, base = floor(cell), f = cell - base;
   float total = 0;
   for (int y = 0; y < 2; y++)
    for (int x = 0; x < 2; x++) {
     int2 p = clamp(int2(base) + int2(x, y), 0, int2(size) - 1);
     float raw = _CameraDepthTexture.Load(int3(p, 0));
     total += (x ? f.x : 1 - f.x) * (y ? f.y : 1 - f.y) * (1 / (_SightMetres.x * raw + _SightMetres.y) > ahead - leeway ? 1 : 0);
    }
   return total;
  }
  // The game's filter takes the three colours' sum: a third of it in each. Not past where it is white, or a blur would spread it.
  float4 light (float sum) { return float4((min(sum, _LaserOut.x) * _LaserOut.y / 3).xxx, 0); }
  ENDCG
  Pass {
   CGPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #pragma target 4.0
   struct v2f {
    float4 pos : SV_POSITION;
    noperspective float2 at : TEXCOORD0;           // in pixels
    nointerpolation float4 ends : TEXCOORD1;       // the line's, in pixels
    nointerpolation float4 depths : TEXCOORD2;     // one over the depth at each end, and how far along the beam each is, by that
   };
   v2f vert (uint id : SV_VertexID) {
    v2f o = (v2f)0;
    float4 a = mul(UNITY_MATRIX_VP, float4(_LaserFrom.xyz, 1)), b = mul(UNITY_MATRIX_VP, float4(_LaserTo.xyz, 1));
    const float near = 0.03;
    o.pos = float4(0, 0, -1, 1);
    if (a.w < near && b.w < near)
     return o;
    // (The part behind the eye cut off: it has no place in the picture.)
    float ya = a.w < near ? (near - a.w) / (b.w - a.w) : 0, yb = b.w < near ? (near - a.w) / (b.w - a.w) : 1;
    float4 from = lerp(a, b, ya), to = lerp(a, b, yb);
    float2 pa = (from.xy / from.w * 0.5 + 0.5) * _LaserFrame.xy, pb = (to.xy / to.w * 0.5 + 0.5) * _LaserFrame.xy;
    float2 along = pb - pa;
    float far = length(along);
    along = far > 0.001 ? along / far : float2(1, 0);
    float2 corner = corners[id];
    float4 end = corner.x > 0.5 ? to : from;
    float wide = _LaserColour.w * _LaserFrame.z * _LaserFrame.y * 0.5 / end.w + 3 * _LaserFrame.w;
    o.at = (corner.x > 0.5 ? pb : pa) + float2(-along.y, along.x) * corner.y * wide;
    o.pos = float4((o.at / _LaserFrame.xy * 2 - 1), 0.5, 1);
    o.ends = float4(pa, pb);
    o.depths = float4(1 / from.w, 1 / to.w, ya / from.w, yb / to.w);
    return o;
   }
   float4 frag (v2f i) : SV_Target {
    float2 along = i.ends.zw - i.ends.xy, off = i.at - i.ends.xy;
    float far = max(length(along), 0.001), t = saturate(dot(off, along) / (far * far));
    float apart = abs(off.x * along.y - off.y * along.x) / far;
    float over = lerp(i.depths.x, i.depths.y, t), y = lerp(i.depths.z, i.depths.w, t) / over;
    float own = _LaserColour.w * _LaserFrame.z * _LaserFrame.y * 0.5 * over, drawn = sqrt(own * own + _LaserFrame.w * _LaserFrame.w);
    float across = apart / drawn;
    if (across >= 1)
     return 0;
    float3 place = lerp(_LaserFrom.xyz, _LaserTo.xyz, y) * _LaserTo.w;
    float smoke = tex3Dlod(_LaserSmoke, float4(place + float3(0, -0.5 * _Time.x, 0), 0)).a
     + 0.4 * tex3Dlod(_LaserSmoke, float4(place * 3.94 + float3(2 * _SinTime.x, 0, _Time.x), 0)).a;
    float sum = dot(_LaserColour.rgb, 1) * lerp(4, _LaserFrom.w, y) * tex2Dlod(_LaserTex, float4(0.5 + 0.5 * across, 0.5, 0, 0)).r * smoke * smoke * smoke;
    return light(sum * own / drawn) * seen(i.pos.xy, 1 / over, 0.002);
   }
   ENDCG
  }
  Pass {
   CGPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #pragma target 4.0
   struct v2f {
    float4 pos : SV_POSITION;
    noperspective float2 off : TEXCOORD0;          // from the middle, in pixels
    nointerpolation float4 shape : TEXCOORD1;      // the inverse of its spread: xx, xy, yy; and its light's share
    nointerpolation float ahead : TEXCOORD2;
   };
   v2f vert (uint id : SV_VertexID) {
    v2f o = (v2f)0;
    float4 c = mul(UNITY_MATRIX_VP, float4(_LaserPlace.xyz, 1));
    o.pos = float4(0, 0, -1, 1);
    if (c.w < 0.03)
     return o;
    // Its quad lies on the surface it falls on: its two half sides as they are seen, in pixels.
    float4 x = mul(UNITY_MATRIX_VP, float4(_LaserAcross.xyz, 0)), y = mul(UNITY_MATRIX_VP, float4(_LaserUp.xyz, 0));
    float2 middle = c.xy / c.w;
    float2 u = (x.xy - middle * x.w) / c.w * 0.5 * _LaserFrame.xy, v = (y.xy - middle * y.w) / c.w * 0.5 * _LaserFrame.xy;
    float least = _LaserFrame.w * _LaserFrame.w;
    float xx = u.x * u.x + v.x * v.x + least, xy = u.x * u.y + v.x * v.y, yy = u.y * u.y + v.y * v.y + least, det = max(xx * yy - xy * xy, 1e-9);
    o.shape = float4(yy, -xy, xx, 0) / det;
    o.shape.w = abs(u.x * v.y - u.y * v.x) / sqrt(det);
    float2 corner = float2(corners[id].x * 2 - 1, corners[id].y);
    o.off = corner * sqrt(float2(xx, yy));
    o.pos = float4(middle + o.off * 2 / _LaserFrame.xy, 0.5, 1);
    o.ahead = c.w;
    return o;
   }
   float4 frag (v2f i) : SV_Target {
    float r = sqrt(max(i.off.x * i.off.x * i.shape.x + 2 * i.off.x * i.off.y * i.shape.y + i.off.y * i.off.y * i.shape.z, 0));
    if (r >= 1)
     return 0;
    float sum = dot(_LaserColour.rgb, 1) * _LaserColour.w * tex2Dlod(_LaserTex, float4(0.5 + 0.5 * r, 0.5, 0, 0)).r;
    return light(sum * i.shape.w) * seen(i.pos.xy, i.ahead, 0.05 + 0.02 * i.ahead);
   }
   ENDCG
  }
 }
}
