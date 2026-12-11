using System;
using System.Collections.Generic;

namespace WorldGen.Generation.Showcase
{
    /// <summary>
    /// Темп показа: какой этап рисовать сейчас и насколько он проигран. Этап k начинается в
    /// max(приход k, начало k−1 + MinStageSeconds) — каждый виден не меньше секунды и ни один не
    /// пропускается, даже если снимки пришли пачкой. Доиграв этап раньше, чем пришёл следующий,
    /// показ ждёт (waiting — лист «дышит» рябью).
    /// </summary>
    public sealed class ShowcasePacer
    {
        public const float MinStageSeconds = 1.0f;

        readonly List<ShowcaseSnapshot> snaps = new List<ShowcaseSnapshot>();
        readonly List<float> starts = new List<float>();
        bool finished;
        int shown = -1;

        public void Arrive(ShowcaseSnapshot s, float now)
        {
            float start = starts.Count == 0 ? now : Math.Max(now, starts[starts.Count - 1] + MinStageSeconds);
            snaps.Add(s);
            starts.Add(start);
        }

        public void MarkFinished(float now) => finished = true;

        /// <summary>Снимок этапа, показанного последним вызовом Sample (null — снимков ещё нет).</summary>
        public ShowcaseSnapshot Current => shown >= 0 ? snaps[shown] : null;

        public (ShowcaseStage stage, float t, bool waiting) Sample(float now)
        {
            if (snaps.Count == 0) { shown = -1; return (ShowcaseStage.Land, 0f, true); }
            int k = 0;
            for (int i = 1; i < starts.Count; i++) if (starts[i] <= now) k = i;
            shown = k;
            float t = Math.Min(1f, Math.Max(0f, (now - starts[k]) / MinStageSeconds));
            bool waiting = t >= 1f && k == snaps.Count - 1;
            return (snaps[k].Stage, t, waiting);
        }

        public bool Done(float now)
        {
            if (!finished || snaps.Count == 0) return false;
            int last = snaps.Count - 1;
            return snaps[last].Stage == ShowcaseStage.Coast && now >= starts[last] + MinStageSeconds;
        }
    }
}
