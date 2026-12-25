// The goggles' housing about a sealed thermal's eyepieces, by a light of its own (NightVisionHousing.cs): the frame holds only
// what the screen shows (the main camera narrowed to it), and nothing of the level's light with it. Drawn from each eye, into
// what the composite takes as that eye's view of the device (NvgBinocular.shader, _LeftEye/_RightEye: its light, and how much
// of the pixel it covers). The light goes with the view: one soft one from above and behind the eyes, a little from everywhere,
// so the housing looks the same wherever and whenever it is worn (the user's, 2026-12-20: "加个静态光也行，不管什么时候在什么位置光照
// 表现都一样"). Down with the goggle on,
// the eyes stand within the soft cups, and what is seen about the screen is the cups' inner wall and, nearer the screen, the
// tube's below them, both in this light (2.0.36: the tube was left dark, and a black ring stood about the screen where the frame
// with the level in it has it as light as the cup; the user's, 2026-12-20: "T-7 里面有一圈没照到"). Out of focus, as near as it is:
// the blur (pass 1).
Shader "KNvgsVanilla/Housing" {
 Properties { _MainTex ("source", 2D) = "black" {} }
 SubShader {
  Pass {
   Cull Back ZWrite On ZTest LEqual
   CGPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #pragma target 3.0
   #include "UnityCG.cginc"
   sampler2D _HousingTex, _HousingBump;
   float4 _HousingColor, _HousingTile;
   float4 _HousingUp, _HousingBack;   // the view's axes in the world (up, toward the eyes)
   float4 _HousingLight;             // x the light from above, y from everywhere, z its glint, w the housing's colour lifted by this much

   struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float3 place : TEXCOORD1; float3 n : TEXCOORD2; float3 t : TEXCOORD3; float3 b : TEXCOORD4; };
   v2f vert (appdata_tan v) {
    v2f o;
    o.pos = UnityObjectToClipPos(v.vertex);
    o.uv = v.texcoord.xy * _HousingTile.xy + _HousingTile.zw;
    o.place = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1)).xyz;
    o.n = UnityObjectToWorldNormal(v.normal);
    o.t = UnityObjectToWorldDir(v.tangent.xyz);
    o.b = cross(o.n, o.t) * v.tangent.w * unity_WorldTransformParams.w;
    return o;
   }

   float4 frag (v2f i) : SV_Target {
    float3 albedo = tex2D(_HousingTex, i.uv).rgb * _HousingColor.rgb;
    float3 bump = UnpackNormal(tex2D(_HousingBump, i.uv));
    float3 n = normalize(i.t * bump.x + i.b * bump.y + i.n * bump.z);
    float3 eye = normalize(-i.place);
    float3 l = normalize(_HousingUp.xyz * 0.9 + _HousingBack.xyz * 0.45);
    // (Wrapped: a wide soft light, no hard edge to its shadow side.)
    float wrap = saturate(dot(n, l) * 0.7 + 0.3);
    float above = 0.65 + 0.35 * dot(n, _HousingUp.xyz);
    float glint = pow(saturate(dot(n, normalize(l + eye))), 24);
    float3 lit = (albedo + _HousingLight.w) * (_HousingLight.x * wrap * wrap + _HousingLight.y * above) + _HousingLight.z * glint;
    return float4(lit, 1);
   }
   ENDCG
  }
  // 1: a soft blur of it along _HousingBlur (xy in uv a step; w how bright it comes out), its cover with it.
  Pass {
   Cull Off ZWrite Off ZTest Always
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   #include "UnityCG.cginc"
   sampler2D _MainTex;
   float4 _HousingBlur;
   float4 frag (v2f_img i) : SV_Target {
    static const float weight[5] = { 0.2270, 0.1946, 0.1216, 0.0541, 0.0162 };
    float4 sum = tex2D(_MainTex, i.uv) * weight[0];
    for (int k = 1; k < 5; k++)
     sum += (tex2D(_MainTex, i.uv + _HousingBlur.xy * k) + tex2D(_MainTex, i.uv - _HousingBlur.xy * k)) * weight[k];
    return float4(sum.rgb * _HousingBlur.w, sum.a);
   }
   ENDCG
  }
 }
}
