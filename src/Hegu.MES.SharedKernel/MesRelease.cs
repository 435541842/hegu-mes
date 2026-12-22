namespace Hegu.MES.SharedKernel;

public static class MesRelease
{
    public static readonly string Version = typeof(MesRelease).Assembly.GetName().Version!.ToString(3);
}
