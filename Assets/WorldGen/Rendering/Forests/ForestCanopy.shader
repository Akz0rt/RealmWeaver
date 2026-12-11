// Масса леса (docs/forest-mountains-spec.md, «Масса — шейдер»): перенос строки FSF из
// docs/forest-mountains-prototype.html. Геометрии леса нет — всё рисуется здесь по текстуре карты
// (ForestWorld.Tex): R — тип, G — D·4, B — переход биомов, A — вода. Выборка вручную (Load):
// фильтр смешал бы номера типов.
//
// Отличия от прототипа — только там, где их требует приложение:
//   • воду, берег и подложку гор шейдер НЕ рисует: под ним карта, она это уже делает. Лес —
//     прозрачный слой поверх карты; где нет ни полога, ни опушки, ни тени — пиксель отброшен;
//   • тень на земле — полупрозрачный чёрный (×0,86 к карте под ней в sRGB), а не умножение своего фона;
//   • глубину пока не пишет (общая глубина с горами — шаг 4); горы лежат поверх леса;
//   • зерно бумаги — только на пикселях леса.
//
// Оси — как в прототипе и расстановке гор: p = (x, −z) мира, y растёт на юг (вниз по экрану).
Shader "WorldGen/ForestCanopy"
{
    Properties
    {
        _ForestMap ("Карта леса (RGBA8, точки)", 2D) = "black" {}
    }
    SubShader
    {
        // Общая глубина (шаг 4): полог пишет глубину по точке на ЗЕМЛЕ, которую видно в пикселе, —
        // той же шкалой, что горы и деревья (MountainQuads.Depth). Кто кого закрывает, решает Z-тест.
        Tags { "RenderType"="Transparent" "Queue"="AlphaTest-10" "IgnoreProjector"="True" }
        Cull Off
        ZWrite On
        ZTest LEqual
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include "UnityCG.cginc"

            Texture2D _ForestMap;
            float4 _MapOrigin;      // x, y — начало растра в ячейках мира; z, w — ширина и высота растра
            float _Hc, _Cw, _Amp, _In, _Shade, _Crev, _Var, _InkPx, _Fir, _Mottle;
            float _Seed;
            float _DepthLow, _DepthHigh, _MapZ;     // общая шкала глубины: MountainQuads.Depth(z, 0, _MapZ)
            float4 _Col[6];         // заливка по типу, sRGB
            float4 _Dark[6];        // тень по типу, sRGB
            float _Cs[6];           // множитель кроны по типу

            #define H 2.0
            #define AN 1.6

            struct appdata { float4 vertex : POSITION; };
            struct v2f { float4 pos : SV_POSITION; float2 w : TEXCOORD0; };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                // Координаты МЕША, а не мира: меш лежит под объектом карты в её осях, ровно как
                // растр, — сдвиг или масштаб объекта карты не уводит выборку от прямоугольников.
                o.w = float2(v.vertex.x, -v.vertex.z);
                return o;
            }

            uint hsh(int2 c, uint s)
            {
                uint x = uint(c.x) * 374761393u + uint(c.y) * 668265263u + s * 1274126177u;
                x = (x ^ (x >> 13u)) * 1274126177u; x ^= x >> 16u; x *= 2246822519u; x ^= x >> 13u;
                return x;
            }
            float h01(int2 c, uint s) { return float(hsh(c, s)) / 4294967295.0; }

            // Value noise на том же хэше, что кроны.
            float vn(float2 p, uint s)
            {
                float2 i = floor(p), f = frac(p); f = f * f * (3.0 - 2.0 * f); int2 a = int2(i);
                return lerp(lerp(h01(a, s), h01(a + int2(1, 0), s), f.x),
                            lerp(h01(a + int2(0, 1), s), h01(a + int2(1, 1), s), f.x), f.y);
            }

            // Пятна тона внутри массы леса (спека, дополнение 2026-12-11): крупные тёмные и светлые
            // участки. g — точка ЗЕМЛИ, поэтому пятна не плывут при прокрутке и зуме. _Mottle = 0 — как раньше.
            float3 mottle(float3 base, float3 shade, float2 g, uint seed)
            {
                float m = vn(g / 34.0, seed + 70u) * 0.65 + vn(g / 13.0, seed + 71u) * 0.35;
                base = lerp(base, lerp(base, shade, 0.55), smoothstep(0.54, 0.70, m) * _Mottle);
                base = lerp(base, base * 1.16 + float3(0.015, 0.025, 0.0), smoothstep(0.44, 0.28, m) * _Mottle);
                return base;
            }

            float4 fc(int2 i)
            {
                i -= int2(_MapOrigin.xy);
                if (i.x < 0 || i.y < 0 || i.x >= int(_MapOrigin.z) || i.y >= int(_MapOrigin.w)) return 0;
                return _ForestMap.Load(int3(i, 0));
            }
            float4 bil(float2 w)
            {
                float2 f = w / H - 0.5; float2 i = floor(f); float2 t = f - i; int2 a = int2(i);
                return lerp(lerp(fc(a), fc(a + int2(1, 0)), t.x), lerp(fc(a + int2(0, 1)), fc(a + int2(1, 1)), t.x), t.y);
            }
            int typeAt(float2 w) { return int(fc(int2(floor(w / H))).r * 255.0 + 0.5); }
            float Dat(float2 w) { return bil(w).g * 63.75; }

            static const float2 Dir8[8] = { float2(1, 0), float2(0.7071, 0.7071), float2(0, 1), float2(-0.7071, 0.7071),
                                            float2(-1, 0), float2(-0.7071, -0.7071), float2(0, -1), float2(0.7071, -0.7071) };

            // Тип у края: если клетка пустая — ближайшая непустая из соседних (иначе край режется
            // по клеткам растра).
            int typeNear(float2 p)
            {
                int t = typeAt(p); if (t > 0) return t;
                for (int r = 1; r <= 2; r++)
                    for (int k = 0; k < 8; k++) { t = typeAt(p + Dir8[k] * H * r); if (t > 0) return t; }
                return 0;
            }
            // Тип кроны с переходом биомов: чужой тип с вероятностью m по хэшу кроны.
            int crownType(float2 pw, int2 c, uint seed)
            {
                int a = typeAt(pw); if (a == 0) a = typeNear(pw); if (a == 0) return 0;
                float4 f = fc(int2(floor(pw / H)));
                int pk = int(f.b * 255.0 + 0.5); int ob = pk & 7; float m = float(pk >> 3) / 31.0 * 0.5;
                if (ob > 0 && h01(c, seed + 15u) < m) return ob;
                return a;
            }
            // Форма кроны: круг, а у хвойного — ель остриём вверх с ярусами веток; f < 1 — внутри.
            float crownF(float2 u, bool fir)
            {
                if (!fir) return length(u);
                float k = saturate((u.y + 1.3) / 1.9);
                float hw = (0.06 + 0.74 * k) * (1.0 + 0.13 * sin((u.y + 1.3) * 15.0));
                return max(abs(u.x) / hw, max(1.0 + (-1.3 - u.y) / 0.2, 1.0 + (u.y - 0.6) / 0.25));
            }
            void crowns(float2 g, float cw, float thr, uint seed, out int fnd, out float2 v, out int2 cid,
                        out float sdMin, out int ft, out float frl, out bool ffir)
            {
                float2 q = float2(g.x, g.y * AN) / cw; int2 b = int2(floor(q)); float fy = -1e9;
                fnd = 0; sdMin = 9.0; v = 0; cid = 0; ft = 0; frl = 0; ffir = false;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int2 c = b + int2(dx, dy);
                        float2 p = float2(c) + 0.5 + (float2(h01(c, seed + 3u), h01(c, seed + 4u)) - 0.5) * 0.8;
                        float2 pw = float2(p.x, p.y / AN) * cw;
                        if (Dat(pw) < thr) continue;
                        int tc = crownType(pw, c, seed); if (tc == 0) continue;
                        // Одна сетка на все биомы (иначе шов на стыке); размер кроны типа — радиусом.
                        float r = (0.62 + 0.2 * h01(c, seed + 5u)) * clamp(_Cs[tc], 0.7, 1.25);
                        float2 u = (q - p) / r;
                        bool fir = tc == 2 && h01(c, seed + 16u) < _Fir;   // в хвойном ели преобладают
                        if (tc == 2 && !fir) u /= 0.75;                   // круглые кроны среди елей мельче
                        float f = crownF(u, fir);
                        sdMin = min(sdMin, (f - 1.0) * r * (fir ? 0.45 : 1.0));
                        if (f < 1.0 && p.y > fy) { fy = p.y; fnd = 1; v = u; cid = c; ft = tc; frl = f; ffir = fir; }
                    }
            }

            struct fout { fixed4 col : SV_Target; float depth : SV_Depth; };

            // Глубина из клипа: на D3D/Metal/Vulkan z/w уже 0…1, на OpenGL — −1…1.
            float ClipDepth(float4 c)
            {
                float d = c.z / c.w;
                #if defined(SHADER_API_GLCORE) || defined(SHADER_API_GLES) || defined(SHADER_API_GLES3)
                d = d * 0.5 + 0.5;
                #endif
                return d;
            }

            // Глубина точки экрана, если поставить её на высоту общей шкалы по земле z (южнее — выше).
            float depthAt(float2 w, float z)
            {
                float t = saturate((_MapZ - z) / max(_MapZ, 1e-3));
                float4 c = UnityObjectToClipPos(float4(w.x, lerp(_DepthLow, _DepthHigh, t), -w.y, 1.0));
                return ClipDepth(c);
            }

            fout frag(v2f i)
            {
                fout o;
                uint seed = uint(_Seed + 0.5);
                float2 w = i.w;
                float px = 2.0 * unity_OrthoParams.y / _ScreenParams.y;     // единиц мира на точку экрана
                float3 ink = float3(0.15, 0.11, 0.08);                    // сепия, не чёрный
                float hs = (w.x + w.y) * 0.7071 / max(_Cw * 0.24, 0.55); float hfw = max(fwidth(hs), 1e-5);
                float hatchL = 1.0 - smoothstep(0.35, 1.35, abs(frac(hs) - 0.5) / hfw);   // штрих ≈1 точка на любом зуме

                // Верх полога: пиксель показывает вершину колонны леса, стоящей на hc южнее.
                float2 g = w + float2(0, _Hc);
                int fnd; float2 v; int2 cid; float sdm; int ft; float frl; bool ffir;
                float cwT = _Cw;
                float thr = _In - _Amp * cwT * 0.4;                       // бугристость края
                crowns(g, cwT, thr, seed, fnd, v, cid, sdm, ft, frl, ffir);
                int t = fnd == 1 ? ft : typeNear(g);
                bool deep = Dat(g) > thr + cwT * 0.9;                     // глубоко внутри — лес, даже без кроны
                float top = (fnd == 1 || deep) ? 1.0 : -1.0;
                float topPx = fnd == 1 ? (-sdm * cwT) / px : 99.0;       // до края своей кроны, в точках экрана

                // Стенка опушки: колонна леса южнее пикселя (в пределах hc), но верх не попал.
                float hit = -1.0;
                for (int k = 0; k < 12; k++) { float tt = _Hc * k / 11.0; if (Dat(w + float2(0, tt)) > _In * 0.6) hit = tt; }
                if (hit >= 0.0 && hit < _Hc)
                {
                    float lo = hit, hi = min(hit + _Hc / 11.0, _Hc);
                    for (int k2 = 0; k2 < 5; k2++) { float m = (lo + hi) * 0.5; if (Dat(w + float2(0, m)) > _In * 0.6) lo = m; else hi = m; }
                    hit = lo;
                }

                float3 col;
                if (top > 0.0 && t > 0)
                {
                    float3 base = mottle(_Col[t].rgb * (1.0 + (h01(cid, seed + 7u) - 0.5) * _Var), _Dark[t].rgb, g, seed);
                    float3 c2 = base;
                    if (fnd == 1)
                    {
                        float ang = atan2(v.y, v.x);
                        float rl = frl * (1.0 + (ffir ? 0.0 : 0.045 * sin(ang * 5.0 + h01(cid, seed + 8u) * 6.28)));   // край «от руки»
                        float sh = dot(v, normalize(float2(0.55, 0.85)));   // теневая сторона — снизу справа
                        c2 = lerp(c2, _Dark[t].rgb, hatchL * smoothstep(0.15, 0.45, sh) * _Shade * 0.9);
                        c2 = lerp(c2, lerp(base, _Dark[t].rgb, 0.45), step(0.62, sh) * step(0.72, rl) * _Shade);
                        // Тушь по верхней дуге кроны: тонкая, местами прерванная.
                        float dpx = (1.0 - rl) * cwT * (ffir ? 0.3 : 0.75) / px;
                        float arcA = (1.0 - smoothstep(0.6, 1.6, dpx)) * smoothstep(0.35, -0.15, v.y);
                        float seg = h01(int2(int(floor((ang + 3.1416) * 2.2)), cid.x * 131 + cid.y), seed + 12u);
                        c2 = lerp(c2, ink, arcA * step(0.28, seg) * _Crev * 0.85);
                    }
                    else c2 = lerp(base, _Dark[t].rgb, 0.55 + 0.4 * hatchL);   // просвет между кронами
                    col = c2;
                    // Тушь — только по внешнему силуэту: у края кроны, а чуть севернее — уже не полог.
                    float outer = (Dat(g - float2(0, cwT * 0.5)) < thr || Dat(g - float2(cwT * 0.45, 0)) < thr
                                   || Dat(g + float2(cwT * 0.45, 0)) < thr) ? 1.0 : 0.0;
                    if (_InkPx > 0.0) col = lerp(col, ink, (1.0 - smoothstep(_InkPx, _InkPx + 1.0, topPx)) * outer * smoothstep(0.1, -0.4, v.y));
                }
                else if (hit >= 0.0)
                {
                    int tw = max(typeNear(w + float2(0, hit)), 1);
                    float y = hit; float hgt = y / max(_Hc, 1e-3);          // 0 — земля, 1 — верх стенки
                    float3 c2;
                    // Колонки стенки; в хвойном большинство — ели с кроной почти до земли.
                    float sp = max(_Cw * 0.7, 0.8); float k0 = floor(w.x / sp); float best = 9.0; float bdx = 0; float bhh = 1; int fir = 0;
                    if (tw == 2)
                    {
                        for (int dk = -1; dk <= 1; dk++)
                        {
                            float kk = k0 + dk; int2 ck = int2(int(kk), 17);
                            if (h01(ck, seed + 16u) >= _Fir) continue;
                            float xc = (kk + 0.5 + (h01(ck, seed + 18u) - 0.5) * 0.6) * sp; float hh = _Hc * (0.92 + 0.25 * h01(ck, seed + 19u));
                            float dx = w.x - xc; float yy = saturate(y / hh);
                            float hw = y < _Hc * 0.07 ? sp * 0.07 : sp * 0.62 * pow(1.0 - yy, 0.9) * (1.0 + 0.14 * sin(y / sp * 9.0 + kk));
                            float e = abs(dx) / max(hw, 1e-4);
                            if (y < hh && e < 1.0 && e < best) { best = e; bdx = dx; bhh = hw; fir = 1; }
                        }
                    }
                    if (fir == 1)
                    {
                        float3 fb = mottle(_Col[2].rgb * 0.92, _Dark[2].rgb, w + float2(0, hit), seed);
                        c2 = lerp(fb, _Dark[2].rgb, hatchL * step(0.0, bdx) * _Shade * 0.9);   // тень справа — штрихом
                        float epx = (1.0 - best) * bhh / px;
                        c2 = lerp(c2, ink, (1.0 - smoothstep(0.5, 1.4, epx)) * 0.85);        // контур ели
                    }
                    else
                    {
                        // Лиственные (и круглые кроны среди елей): листва сверху, под ней стволы.
                        float lt = tw == 2 ? 0.25 : 0.5;
                        c2 = _Dark[tw].rgb * (hgt > lt ? 0.95 : 0.72);
                        float kc = floor(w.x / 1.15); float xc = (kc + 0.5 + (h01(int2(int(kc), 3), seed + 13u) - 0.5) * 0.5) * 1.15;
                        float len = lt + 0.2 * h01(int2(int(kc), 4), seed + 14u);
                        float st = (1.0 - smoothstep(0.4, 1.3, abs(w.x - xc) / px)) * step(hgt, len);
                        c2 = lerp(c2, ink, st * 0.75);
                        if (tw == 2) c2 = lerp(c2, _Dark[2].rgb * 0.55, 0.35);   // просвет между елями
                    }
                    col = c2;
                    // Линия опушки у земли.
                    float dg = Dat(w) - _In * 0.6; float lw = _InkPx * 0.8 * px;
                    if (lw > 0.0) col = lerp(col, ink, (1.0 - smoothstep(lw, lw + px, abs(dg))) * step(hit, _Hc * 0.3));
                }
                else
                {
                    // Тень леса на земле: карта под ней темнеет до 0,86. Как в прототипе — только
                    // там, где нет ни верха полога, ни опушки.
                    clip(top > 0.0 ? -1.0 : 1.0);
                    float dn = Dat(w - float2(0, 1.5));
                    clip(dn > _In * 0.6 ? 1.0 : -1.0);
                    // ×0,86 в sRGB, как в прототипе. Проект смешивает в линейном пространстве, там
                    // это 0,86^2,2 ≈ 0,72, то есть непрозрачность 0,28.
                    // Тень лежит на самой карте: глубина — земли (высота 0), чтобы не прятать ничего
                    // над картой.
                    float4 gc = UnityObjectToClipPos(float4(w.x, 0.0, -w.y, 1.0));
                    o.depth = ClipDepth(gc);
                    #ifdef UNITY_COLORSPACE_GAMMA
                    o.col = fixed4(0, 0, 0, 0.14);
                    #else
                    o.col = fixed4(0, 0, 0, 0.28);
                    #endif
                    return o;
                }

                col *= 0.965 + 0.05 * h01(int2(i.pos.xy / 1.5), 97u);   // зерно бумаги
                #ifndef UNITY_COLORSPACE_GAMMA
                col = GammaToLinearSpace(col);
                #endif
                o.col = fixed4(col, 1);
                // Верх полога — земля колонны (g, на hc южнее пикселя); опушка — земля под стенкой.
                o.depth = depthAt(w, (top > 0.0 && t > 0) ? -g.y : -(w.y + hit));
                return o;
            }
            ENDCG
        }
    }
}
