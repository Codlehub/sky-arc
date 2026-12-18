// Вывод готового кадра на экран. Слои хранят цвета «как в canvas» (без пересчёта гаммы), поэтому в проекте
// с линейным цветовым пространством кадр переводится в линейное перед записью в экранный буфер.
Shader "SkyArc/Present"
{
  Properties { _MainTex ("Texture", 2D) = "white" {} }
  SubShader
  {
    Cull Off ZWrite Off ZTest Always
    Blend Off
    Pass
    {
      CGPROGRAM
      #pragma vertex vert
      #pragma fragment frag
      #include "UnityCG.cginc"
      sampler2D _MainTex;
      struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
      v2f vert(appdata_base v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.texcoord.xy; return o; }
      float4 frag(v2f i) : SV_Target
      {
        float4 c = tex2D(_MainTex, i.uv);
        #ifndef UNITY_COLORSPACE_GAMMA
        c.rgb = GammaToLinearSpace(c.rgb);
        #endif
        c.a = 1;
        return c;
      }
      ENDCG
    }
  }
}
