// The infrared lasers and lights added to the light the tubes are given. (Two passes of K-3PS-C 3.0.0's NvgTube.shader.)
Shader "KNvgsLite/IrAdd" {
 Properties { _MainTex ("source", 2D) = "black" {} }
 SubShader {
  // 0: a magnified sight's lens, its mesh drawn over the frame the tube is given: what is there at _SightLight of its light
  // (GogglesLasers.cs). Not where something nearer stands before it (the eyepiece's rim, as the gun sways): its own distance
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
 }
}
