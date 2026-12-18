// Закраска слоя рисования (SkyArc.Gfx → UnitySurface): сплошной цвет, картинка, линейный и круговой градиент,
// цветовой фильтр CSS, наложение soft-light. Цвета — в «сыром» виде (как в canvas), альфа предумножена.
Shader "SkyArc/Canvas"
{
  Properties
  {
    _MainTex ("Texture", 2D) = "white" {}
    _SrcBlend ("Src", Float) = 1
    _DstBlend ("Dst", Float) = 10
    _StencilRef ("Ref", Float) = 0
    _StencilComp ("Comp", Float) = 8
    _StencilPass ("Pass", Float) = 0
    _StencilFail ("Fail", Float) = 0
    _StencilRead ("Read", Float) = 255
    _StencilWrite ("Write", Float) = 255
    _ColorMask ("ColorMask", Float) = 15
  }
  SubShader
  {
    Tags { "Queue" = "Transparent" "RenderType" = "Transparent" }
    Cull Off ZWrite Off ZTest Always
    Blend [_SrcBlend] [_DstBlend]
    ColorMask [_ColorMask]
    Stencil
    {
      Ref [_StencilRef]
      Comp [_StencilComp]
      Pass [_StencilPass]
      Fail [_StencilFail]
      ReadMask [_StencilRead]
      WriteMask [_StencilWrite]
    }
    Pass
    {
      CGPROGRAM
      #pragma vertex vert
      #pragma fragment frag
      #include "UnityCG.cginc"

      sampler2D _MainTex;
      sampler2D _BackTex;        // копия слоя под закраской (для soft-light)
      float4 _BackSize;          // 1/ширина, 1/высота слоя
      float _Mode;               // 0 — картинка × цвет вершины, 1 — линейный градиент, 2 — круговой градиент
      float _Premul;             // 1 — картинка уже с предумноженной альфой (другой слой)
      float _UseFilter;
      float _SoftLight;
      float4x4 _FilterM;
      float4 _FilterO;
      float4 _GradA;             // линейный: x0, y0, dx/len², dy/len²; круговой: cx, cy, r0, 1/(r1 − r0)
      float _GradCount;
      float4 _GradColors[8];     // предумноженные
      float _GradOffsets[8];

      struct v2f
      {
        float4 pos : SV_POSITION;
        float4 color : COLOR;
        float2 uv : TEXCOORD0;
        float4 spos : TEXCOORD1;
      };

      v2f vert(appdata_full v)
      {
        v2f o;
        o.pos = UnityObjectToClipPos(v.vertex);
        o.color = v.color;
        o.uv = v.texcoord.xy;
        o.spos = ComputeScreenPos(o.pos);
        return o;
      }

      float4 gradAt(float t)
      {
        float4 c = _GradColors[0];
        for (int i = 1; i < 8; i++)
        {
          if (i < _GradCount)
          {
            float span = _GradOffsets[i] - _GradOffsets[i - 1];
            float k = span <= 0 ? step(_GradOffsets[i], t) : saturate((t - _GradOffsets[i - 1]) / span);
            c = lerp(c, _GradColors[i], k);
          }
        }
        return c;
      }

      float softD(float cb) { return cb <= 0.25 ? ((16 * cb - 12) * cb + 4) * cb : sqrt(cb); }
      float softCh(float cb, float cs)
      {
        return cs <= 0.5 ? cb - (1 - 2 * cs) * cb * (1 - cb) : cb + (2 * cs - 1) * (softD(cb) - cb);
      }

      float4 frag(v2f i) : SV_Target
      {
        float4 c;
        if (_Mode < 0.5)
        {
          c = tex2D(_MainTex, i.uv);
          if (_Premul < 0.5) c.rgb *= c.a;
          if (_UseFilter > 0.5)
          {
            float3 s = c.a > 0 ? c.rgb / c.a : float3(0, 0, 0);
            float4 r = mul(_FilterM, float4(s, c.a)) + _FilterO;
            r = saturate(r);
            c = float4(r.rgb * r.a, r.a);
          }
          c *= i.color;
        }
        else
        {
          float t;
          if (_Mode < 1.5) t = dot(i.uv - _GradA.xy, _GradA.zw);
          else t = (length(i.uv - _GradA.xy) - _GradA.z) * _GradA.w;
          c = gradAt(t) * i.color.a;
        }
        if (_SoftLight > 0.5)
        {
          float2 suv = i.spos.xy / i.spos.w;
          float4 b = tex2D(_BackTex, suv);
          float3 cb = b.a > 0 ? b.rgb / b.a : float3(0, 0, 0);
          float3 cs = c.a > 0 ? c.rgb / c.a : float3(0, 0, 0);
          float3 bl = float3(softCh(cb.r, cs.r), softCh(cb.g, cs.g), softCh(cb.b, cs.b));
          // источник поверх подложки с формулой смешения; выводится «как есть» (Blend One Zero задаёт код)
          float3 co = (1 - b.a) * cs + b.a * bl;
          float a = c.a + b.a * (1 - c.a);
          float3 rgb = c.a * co + (1 - c.a) * b.rgb;
          return float4(rgb, a);
        }
        return c;
      }
      ENDCG
    }
  }
}
