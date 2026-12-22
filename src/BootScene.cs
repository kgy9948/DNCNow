// DNCNow 부팅 애니메이션 장면 (NowKit/Boot/gen_boot.py 가 만든 파일. 고치려면 거기서)
internal static class BootScene
{
    public static readonly int Light = 0xFF4F8B, Dark = 0x8A1FD0, Ms = 980;
    public static readonly string[] Parts =
    {
        "S|M51,31.5V44|y 80 420 -44 0 i;y 420 500 0 3;y 500 640 0 -3 io",
        "F|M51,61l-11.5,-13h23z|y 80 420 -44 0 i;y 420 500 0 3;y 500 640 0 -3 io",
        "S|M31,55v8a7.5,7.5 0 0,0 7.5,7.5H77|a 400 430 0 1;tr 400 760 0 1 io",
        "S|M69,62l8.5,8.5l-8.5,8.5|a 700 780 0 1;x 700 880 -12 0 b",
        "W|430",
    };
}
