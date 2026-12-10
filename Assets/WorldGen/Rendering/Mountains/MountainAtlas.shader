// Горы v2 (шаг 3): одна гора — один прямоугольник с картинкой из атласа.
//
// Договор каналов атласа — MountainAtlasLayout; эталон формул — Tools/mountain-harness/AtlasLook.cs
// (тот же расчёт на процессоре, по нему смотрели атлас до Unity):
//   R — тело; G — расстояние до середины линии (точки атласа / 32); A — полуширина линии при
//   густоте 1 (так же); 0 — линии нет; B — крошка: 255 у всех слоёв, 170 со слоя 1, 85 только ядро.
//   w = A > 0 ? max(A·густота, MinInkPx·fw) : 0;  тушь = 1 − smoothstep(w − fw, w + fw, G).
//   Вырез — по max(тело, тушь), иначе наружная половина линии пропала бы.
//
// Тон: место на шкале палитры (у подошвы и у вершины — из вершин, по MountainFill.Tone), краски
// MtnL/MtnS и тушь — из материала. Смешение — в sRGB, как у прежнего слоя (MountainFill.Blend
// по байтам), и только потом перевод в линейное пространство: иначе тон съехал бы.
//
// Глубина: тело пишет её; ближняя гора стоит выше над картой (MountainQuads.Depth).
Shader "WorldGen/MountainAtlas"
{
    Properties
    {
        _MainTex ("Атлас", 2D) = "black" {}
        _Light ("Светлый конец (sRGB)", Vector) = (0.55, 0.59, 0.64, 1)
        _Dark ("Тёмный конец (sRGB)", Vector) = (0.16, 0.18, 0.22, 1)
        _Ink ("Тушь (sRGB)", Vector) = (0.102, 0.086, 0.071, 1)
        _MinInkPx ("Тоньше не бывает, точек экрана", Float) = 0.2
        _MinScreenPx ("Мельче — не рисовать, точек экрана", Float) = 3
    }
    SubShader
    {
        // До всех полупрозрачных слоёв: значки точек, превью реки и кольцо кисти стоят выше и
        // рисуются позже — поверх гор; берег (0,3) ниже и под ними.
        Tags { "RenderType"="TransparentCutout" "Queue"="AlphaTest" "IgnoreProjector"="True" }
        Cull Off
        ZWrite On
        ZTest LEqual
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            float4 _Light, _Dark, _Ink;
            float _MinInkPx, _MinScreenPx;

            // Числа договора атласа (MountainAtlasLayout).
            #define CELL_PX 128.0
            #define MARGIN_PX 14.0
            #define FRAME_PX 100.0
            #define RANGE_PX 32.0

            struct appdata
            {
                float4 vertex : POSITION;
                float3 uv : TEXCOORD0;     // u, v атласа; доля высоты прямоугольника
                float4 shade : TEXCOORD1;  // тон подошвы, тон вершины, густота, порог крошки
                float3 apex : TEXCOORD2;   // вершина на плане (x, z), высота горы
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 uv : TEXCOORD0;
                float4 shade : TEXCOORD1;
            };

            v2f vert(appdata v)
            {
                v2f o;
                float4 p = v.vertex;
                // Гора ниже порога в точках экрана схлопывается в точку: вдали это не горы, а сор.
                float pxPerUnit = _ScreenParams.y / max(1e-4, 2.0 * unity_OrthoParams.y);
                if (v.apex.z * pxPerUnit < _MinScreenPx) p.xz = v.apex.xy;
                o.pos = UnityObjectToClipPos(p);
                o.uv = v.uv;
                o.shade = v.shade;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float4 c = tex2D(_MainTex, i.uv.xy);
                float body = c.r, g = c.g, b = c.b, a = c.a;

                // Сколько точек атласа приходится на точку экрана.
                float2 texel = i.uv.xy * _MainTex_TexelSize.zw;
                float perScreen = max(max(fwidth(texel.x), fwidth(texel.y)), 1e-4);
                float fw = perScreen / RANGE_PX;

                float w = a > 0.0 ? max(a * i.shade.z, _MinInkPx * fw) : 0.0;
                float ink = w > 0.0 ? 1.0 - smoothstep(w - fw, w + fw, g) : 0.0;

                // Крошка: вблизи — порог своего слоя; вдали, где мип уже усреднил точки, — доля.
                float thr = i.shade.w - 0.01;
                float hard = b >= thr ? 1.0 : 0.0;
                float soft = min(1.0, b / max(0.01, thr));
                float grit = lerp(hard, soft, saturate(perScreen - 1.0));

                float cover = max(body, ink);
                clip(cover - 0.02);

                float rise = saturate((i.uv.z * CELL_PX - MARGIN_PX) / FRAME_PX);
                float tone = lerp(i.shade.x, i.shade.y, rise);
                float3 fill = lerp(_Light.rgb, _Dark.rgb, tone);
                float dark = max(ink, grit * body);
                float3 col = lerp(fill, _Ink.rgb, dark);
                #ifndef UNITY_COLORSPACE_GAMMA
                col = GammaToLinearSpace(col);
                #endif
                return fixed4(col, saturate(cover));
            }
            ENDCG
        }
    }
}
