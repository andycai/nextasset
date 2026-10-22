namespace Teris3D.Core
{
    /// <summary>
    /// 七种四格骨牌。枚举值同时用作棋盘格子的占用标记（格子存 <c>(int)type + 1</c>），
    /// 因此顺序不要改动。
    /// </summary>
    public enum TetrominoType
    {
        I = 0,
        O = 1,
        T = 2,
        S = 3,
        Z = 4,
        J = 5,
        L = 6,
    }
}
