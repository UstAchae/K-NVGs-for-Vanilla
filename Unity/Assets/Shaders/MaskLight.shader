// How light it is about the player, in one pixel: the mean of the frame the naked eye has. What the goggles' housing throws
// back is about its own colour times that, so the mask, drawn once in a light of one, is laid in times this pixel.
Shader "KNvgsVanilla/MaskLight" {
 Properties { _MainTex ("source", 2D) = "black" {} }
 CGINCLUDE
 #include "UnityCG.cginc"
 sampler2D _MainTex;
 float4 _MaskStep;   // xy the span of one target pixel in uv; z the most one place counts for; w how far it goes this frame
 float4 _MaskTone;   // rgb the player's brightness for the mask, w the least light
 ENDCG
 SubShader {
  Cull Off ZWrite Off ZTest Always
  // 0: the frame down to a few pixels, 8 by 8 looks for each. A lamp or a muzzle counts for no more than _MaskStep.z.
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   #pragma target 3.0
   float4 frag (v2f_img i) : SV_Target {
    float3 sum = 0;
    for (int y = 0; y < 8; y++)
     for (int x = 0; x < 8; x++) {
      float3 c = tex2Dlod(_MainTex, float4(i.uv + (float2(x, y) - 3.5) / 8 * _MaskStep.xy, 0, 0)).rgb;
      sum += min(max(c, 0), _MaskStep.z);   // (max first: a pixel that is no number counts as none)
     }
    return float4(sum / 64, 1);
   }
   ENDCG
  }
  // 1: those few to one, eased from frame to frame (laid over the last frame's by _MaskStep.w).
  Pass {
   Blend SrcAlpha OneMinusSrcAlpha
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   #pragma target 3.0
   float4 frag (v2f_img i) : SV_Target {
    float3 sum = 0;
    for (int y = 0; y < 8; y++)
     for (int x = 0; x < 8; x++)
      sum += tex2Dlod(_MainTex, float4((float2(x, y) + 0.5) / 8, 0, 0)).rgb;
    return float4(max(sum / 64, _MaskTone.w) * _MaskTone.rgb, _MaskStep.w);
   }
   ENDCG
  }
 }
}
