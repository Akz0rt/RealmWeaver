// Деревья над пологом (шаг 3б): одно дерево — один прямоугольник с картинкой из атласа
// (Assets/Resources/Forests/forest-trees.png, договор — ForestTreeAtlas).
//
// Низ дерева закрыт пологом: ниже волнистой линии (кроны перед деревом) — выброс. Формула —
// прототипа (FSS), та же, что ForestTreeAtlas.CutLine. Оси прототипа: x мира, y = _MapH − z.
//
// Дерево, у которого над пологом меньше _MinVisiblePx точек экрана или которое целиком мельче
// _MinScreenPx, схлопывается в точку: вдали это не деревья, а сор.
//
// Глубина (шаг 4) — по основанию дерева, общая шкала с горами и пологом (MountainQuads.Depth):
// прямоугольник стоит над картой на этой высоте. Южное дерево перед северным, гора перед деревом
// за ней, кроны южнее дерева — перед его низом.
Shader "WorldGen/ForestTree"
{
    Properties
    {
        _MainTex ("Атлас деревьев", 2D) = "white" {}
        _MapH ("Высота карты, ед.", Float) = 0
        _MinVisiblePx ("Над пологом меньше — не рисовать, точек экрана", Float) = 2
        _MinScreenPx ("Мельче — не рисовать, точек экрана", Float) = 3
    }
    SubShader
    {
        Tags { "RenderType"="TransparentCutout" "Queue"="AlphaTest-5" "IgnoreProjector"="True" }
        Cull Off
        ZWrite On
        ZTest LEqual
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float _MapH, _MinVisiblePx, _MinScreenPx;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                float4 cut : TEXCOORD1;    // строка обрезки, радиус волны, x дерева, видимая высота
                float3 base : TEXCOORD2;   // основание (x, z) и рост дерева
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 cut : TEXCOORD1;
                float2 w : TEXCOORD2;
            };

            v2f vert(appdata v)
            {
                v2f o;
                float4 p = v.vertex;
                float pxPerUnit = _ScreenParams.y / max(1e-4, 2.0 * unity_OrthoParams.y);
                if (v.base.z * pxPerUnit < _MinScreenPx || v.cut.w * pxPerUnit < _MinVisiblePx) p.xz = v.base.xy;
                o.pos = UnityObjectToClipPos(p);
                o.uv = v.uv;
                o.cut = v.cut.xyz;
                o.w = float2(v.vertex.x, _MapH - v.vertex.z);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                fixed4 c = tex2D(_MainTex, i.uv);
                clip(c.a - 0.5);
                float cr = i.cut.y, per = 1.6 * cr;
                float l = frac((i.w.x - i.cut.z) / per + 0.5) - 0.5;
                float dx = l * per;
                float yb = i.cut.x + 0.15 * cr - sqrt(max(0.0, 0.7225 * cr * cr - dx * dx));
                clip(yb - i.w.y);
                return fixed4(c.rgb, 1);
            }
            ENDCG
        }
    }
}
