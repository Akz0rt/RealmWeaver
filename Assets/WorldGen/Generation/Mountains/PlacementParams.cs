namespace WorldGen.Generation.Mountains
{
    /// <summary>
    /// Числа расстановки v2 — из техзадания (docs/mountains-v2-spec.txt, «Параметры из
    /// прототипа»), подобранные в прототипе. Это константы, а не поля инспектора: число, которое
    /// можно случайно сдвинуть в сцене, рано или поздно оказывается сдвинутым (урок MountainInk).
    ///
    /// Экземпляр нужен только стенду: проверка «клякса при mainPeakFloor = 0» сравнивает две
    /// расстановки. Приложение берёт <see cref="Default"/>.
    /// </summary>
    public sealed class PlacementParams
    {
        /// <summary>Шаг растра маски и поля D, единиц мира. Сетка от НАЧАЛА МИРА, а не от рамки
        /// массива. 2 — как в прототипе: на этом шаге подобраны все числа ниже.</summary>
        public const float RasterStep = 2f;

        /// <summary>Тоньше этого линия туши на экране не бывает, в пикселях (для шейдера, шаг 3).</summary>
        public const double MinInkPx = 0.2;

        public double R = 7;
        public double Anisotropy = 1.6;
        public double GridStepR = 0.45;
        public double K = 0.25;
        public double PeakFloorR = 1.6;
        public double PeakGamma = 0.8;
        public double PeakWidthPerHalfWidth = 0.65;
        public double RMinR = 0.25;
        public double RMaxR = 1.9;
        public double Sigma = 0.4;
        public double NoiseAmplitude = 0.25;
        public double NoisePeriod = 40;
        public double GapThreshold = 0;
        public double GapWeightThinRidge = 0.4;
        public double HeightPerRadius = 1.9;
        public int WorldSeed = 37;
        public double TierBandR = 2;
        /// <summary>Наибольший номер слоя массы: слоёв три, 0…2.</summary>
        public int MaxTier = 2;

        public static PlacementParams Default => new PlacementParams();

        /// <summary>Копия с другим «полом» главных вершин (в долях R).</summary>
        public PlacementParams With(double floor)
        {
            var p = (PlacementParams)MemberwiseClone();
            p.PeakFloorR = floor;
            return p;
        }
    }
}
