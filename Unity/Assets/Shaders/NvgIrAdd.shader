// The infrared lasers and lights added to the light the tubes are given. (Passes of K-3PS-C 3.0.0's NvgTube.shader.)
Shader "KNvgsVanilla/IrAdd" {
 Properties { _MainTex ("source", 2D) = "black" {} }
 SubShader {
  // 0: a magnified sight's lens, its mesh drawn over the frame the tube is given: what is there at _SightLight of its light
  // (GogglesScope.cs). Not where something nearer stands before it (the eyepiece's rim, as the gun sways): its own distance
  // against the frame's depth, which is drawn jittered and may be smaller than the frame.
  Pass {
   Cull Off ZWrite Off ZTest Always Blend Zero SrcColor
   CGPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #pragma target 3.5
   #include "UnityCG.cginc"
   UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
   float _SightLight;
   float4 _SightFrame;   // xy one over the frame's size, zw where in the depth the frame's point is, from it
   float4 _SightMetres;  // a raw depth to metres: 1 / (x * raw + y)
   struct v2f { float4 pos : SV_POSITION; float ahead : TEXCOORD0; };
   v2f vert (float4 vertex : POSITION) {
    v2f o;
    o.pos = UnityObjectToClipPos(vertex);
    o.ahead = -UnityObjectToViewPos(vertex).z;
    return o;
   }
   float4 frag (v2f i) : SV_Target {
    float raw = SAMPLE_DEPTH_TEXTURE_LOD(_CameraDepthTexture, float4(i.pos.xy * _SightFrame.xy + _SightFrame.zw, 0, 0));
    if (1 / (_SightMetres.x * raw + _SightMetres.y) < i.ahead - 0.004)
     discard;
    return float4(_SightLight.xxx, 1);
   }
   ENDCG
  }
  // 1: the light that reaches the tubes with the lasers' (_IrBeams, GogglesLasers.cs) and the infrared lights' (_IrLit,
  // GogglesIrLights.cs) added. Far past where the
  // tube is white, at most: more would only be spread by the near blur.
  Pass {
   Cull Off ZWrite Off ZTest Always Blend Off
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   #pragma target 3.5
   #include "UnityCG.cginc"
   sampler2D _MainTex, _IrBeams, _IrLit;
   float4 frag (v2f_img i) : SV_Target {
    float4 c = tex2D(_MainTex, i.uv);
    return float4(c.rgb + min(tex2D(_IrBeams, i.uv).rgb + tex2D(_IrLit, i.uv).rgb, 8), c.a);
   }
   ENDCG
  }
  // 2: a magnified sight's lens as it is seen, for the near blur (GogglesDefocus.cs): how much of each point is the lens and
  // not the sight's own rim before it. Its mesh is wider than the opening (the Razor's: 20.9 mm against 18.8), and by the mesh
  // alone a tenth of the rim counted as the picture and stayed sharp. Over the depth's own texels, each at the picture's point it
  // shows (its centre less the jitter), by a tent three texels wide: an edge that stands still however the depth is jittered.
  Pass {
   Cull Off ZWrite Off ZTest Always Blend Off
   CGPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #pragma target 3.5
   #include "UnityCG.cginc"
   UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
   float4 _SightFrame, _SightMetres;   // as in pass 0
   float4 _SightDepth;                 // the depth's width and height, and one over each
   struct v2f { float4 pos : SV_POSITION; float ahead : TEXCOORD0; };
   v2f vert (float4 vertex : POSITION) {
    v2f o;
    o.pos = UnityObjectToClipPos(vertex);
    o.ahead = -UnityObjectToViewPos(vertex).z;
    return o;
   }
   float4 frag (v2f i) : SV_Target {
    float2 at = (i.pos.xy * _SightFrame.xy + _SightFrame.zw) * _SightDepth.xy - 0.5;
    float2 first = floor(at) - 1;
    float open = 0, total = 0;
    [unroll] for (int y = 0; y < 4; y++)
     [unroll] for (int x = 0; x < 4; x++) {
      float2 texel = first + float2(x, y);
      float2 far = saturate(1 - abs(texel - at) / 1.5);
      float w = far.x * far.y;
      float raw = SAMPLE_DEPTH_TEXTURE_LOD(_CameraDepthTexture, float4((texel + 0.5) * _SightDepth.zw, 0, 0));
      open += w * (1 / (_SightMetres.x * raw + _SightMetres.y) >= i.ahead - 0.0015 ? 1 : 0);
      total += w;
     }
    return open / max(total, 1e-4);
   }
   ENDCG
  }
  // 3: a bare screen's light held at the tube's white, _SightLight in each colour (GogglesScope.cs); as pass 0 but for that.
  Pass {
   Cull Off ZWrite Off ZTest Always Blend One One BlendOp Min
   CGPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #pragma target 3.5
   #include "UnityCG.cginc"
   UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
   float _SightLight;
   float4 _SightFrame;   // xy one over the frame's size, zw where in the depth the frame's point is, from it
   float4 _SightMetres;  // a raw depth to metres: 1 / (x * raw + y)
   struct v2f { float4 pos : SV_POSITION; float ahead : TEXCOORD0; };
   v2f vert (float4 vertex : POSITION) {
    v2f o;
    o.pos = UnityObjectToClipPos(vertex);
    o.ahead = -UnityObjectToViewPos(vertex).z;
    return o;
   }
   float4 frag (v2f i) : SV_Target {
    float raw = SAMPLE_DEPTH_TEXTURE_LOD(_CameraDepthTexture, float4(i.pos.xy * _SightFrame.xy + _SightFrame.zw, 0, 0));
    if (1 / (_SightMetres.x * raw + _SightMetres.y) < i.ahead - 0.004)
     discard;
    return float4(_SightLight.xxx, 1);
   }
   ENDCG
  }
 }
}
