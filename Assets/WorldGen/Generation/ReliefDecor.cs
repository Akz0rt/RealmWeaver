using System;
using System.Collections.Generic;

namespace WorldGen.Generation
{
    /// <summary>
    /// «Высота только для рисунка» — фактура суши на карте (ступени яркости + тени склонов).
    ///
    /// Высоты у клетки больше нет (арка «упрощение свойств клеток»), а без неё равнины стали
    /// плоскими — ДМ попросил вернуть фактуру. Это число НЕ хранится и кистями НЕ правится: оно
    /// выводится из места клетки на карте (плавный шум → пологие холмы, соседи похожи) и её номера
    /// (небольшой разброс → гранёный вид клеток, как раньше). Одно и то же место всегда даёт одно и
    /// то же число — узор не «плывёт» ни после сохранения, ни после мазка кисти рядом.
    ///
    /// Соль — от места первой клетки: у разных миров разные холмы, у одного мира — всегда одни.
    /// </summary>
    public static class ReliefDecor
    {
        /// <summary>Частота холмов в единицах карты: ~1 холм на 140 единиц (карта 750 — пять-шесть).</summary>
        public const float HillScale = 1f / 140f;
        /// <summary>Разброс между соседними клетками (гранёный вид).</summary>
        public const float CellJitter = 0.12f;

        public static int SaltOf(IReadOnlyList<VoronoiCell> cells)
            => cells == null || cells.Count == 0 ? 0
             : (int)(Hash((int)Math.Floor(cells[0].Site.X * 1000f), (int)Math.Floor(cells[0].Site.Y * 1000f), 7) * int.MaxValue);

        /// <summary>0 у воды; суша 0,05…0,45 (нижние ступени); горы 0,6…0,95 (верхние).</summary>
        public static float HeightOf(VoronoiCell c, int salt)
        {
            if (c == null || c.IsWater) return 0f;
            float h = Math.Min(1f, Fbm(c.Site.X * HillScale, c.Site.Y * HillScale, salt) / 0.9375f);
            h = Clamp01((h - 0.5f) * 1.6f + 0.5f);   // шум густеет у середины — растягиваем
            float jitter = (Hash(c.Id, 0, salt ^ 0x5bd1) - 0.5f) * CellJitter;
            float b = c.Terrain == CellTerrain.Mountain ? 0.6f + 0.35f * h : 0.05f + 0.4f * h;
            return Clamp01(b + jitter);
        }

        static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;

        static float Hash(int ix, int iy, int s)
        {
            unchecked
            {
                int h = ix * 374761393 + iy * 668265263 + s * 362437;
                h = (h ^ (int)((uint)h >> 13)) * 1274126177;
                h ^= (int)((uint)h >> 16);
                return (uint)h / 4294967296f;
            }
        }

        static float Value(float x, float y, int s)
        {
            int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
            float fx = x - x0, fy = y - y0;
            float u = fx * fx * (3f - 2f * fx), v = fy * fy * (3f - 2f * fy);
            float a = Hash(x0, y0, s), b = Hash(x0 + 1, y0, s), c = Hash(x0, y0 + 1, s), d = Hash(x0 + 1, y0 + 1, s);
            return a * (1 - u) * (1 - v) + b * u * (1 - v) + c * (1 - u) * v + d * u * v;
        }

        static float Fbm(float x, float y, int s)
        {
            float sum = 0f, amp = 0.5f, freq = 1f;
            for (int i = 0; i < 4; i++) { sum += amp * Value(x * freq, y * freq, s + i * 97); freq *= 2f; amp *= 0.5f; }
            return sum;
        }
    }
}
