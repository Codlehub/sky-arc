// Первый проход закраски сложного контура: веер треугольников считает число оборотов в трафарете
// (лицевые +1, обратные −1), цвет не пишется. Второй проход (SkyArc/Canvas) красит там, где счётчик не ноль.
Shader "SkyArc/CanvasWind"
{
  SubShader
  {
    Cull Off ZWrite Off ZTest Always
    ColorMask 0
    Stencil
    {
      Ref 0
      Comp Always
      ReadMask 127
      WriteMask 127
      PassFront IncrWrap
      PassBack DecrWrap
    }
    Pass
    {
      CGPROGRAM
      #pragma vertex vert
      #pragma fragment frag
      #include "UnityCG.cginc"
      float4 vert(float4 v : POSITION) : SV_POSITION { return UnityObjectToClipPos(v); }
      float4 frag() : SV_Target { return float4(0, 0, 0, 0); }
      ENDCG
    }
  }
}
