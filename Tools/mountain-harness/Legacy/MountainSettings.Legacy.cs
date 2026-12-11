namespace WorldGen.Generation.Mountains
{
    // Прежний путь гор (контуры, оси, звенья) — живёт только на стенде: на нём печётся атлас и
    // держатся старые проверки. Приложение рисует горы v2 и этой части не видит.
    public sealed partial class MountainSettings
    {
        /// <summary>Выборка кривой подъёма под нынешнюю остроту. Строится по одной на пересчёт.</summary>
        public LiftSamples Profile() => new LiftSamples(Sharp, MoundBuilder.ProfileSamples);
    }

    /// <summary>
    /// mulberry32 — тот же генератор, что в прототипе, до последнего бита. Не «какой-нибудь
    /// случайный»: от него зависит, совпадёт ли посчитанное у ДМ с посчитанным на стенде, и не
    /// перетасуется ли уже нарисованный хребет между запусками.
    /// </summary>
    public sealed class Mulberry32
    {
        uint state;

        public Mulberry32(uint seed) { state = seed; }

        public float Next()
        {
            unchecked
            {
                state += 0x6D2B79F5u;
                uint t = state;
                t = (t ^ (t >> 15)) * (t | 1u);
                t ^= t + (t ^ (t >> 7)) * (t | 61u);
                return (t ^ (t >> 14)) / 4294967296f;
            }
        }
    }
}
