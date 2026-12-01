namespace Fm27Editor.App;

/// <summary>Display categories for the documented preferred-move bit labels, not suitability ratings.</summary>
internal static class TraitBrowseGroups
{
    public static string Category(int bit) => bit switch
    {
        0 or 1 or 2 or 3 or 4 or 5 or 13 or 19 or 27 or 28 or 29 or 31 or 39 or 40 or 51 or 52 or 57 or 58 or 60 => Loc.T("Movement & Dribbling", "Di chuyển & Rê bóng"),
        6 or 7 or 20 or 22 or 24 or 25 or 26 or 30 or 32 or 43 or 44 or 47 or 55 or 59 => Loc.T("Passing & Link-up", "Chuyền bóng & Phối hợp"),
        8 or 9 or 10 or 11 or 12 or 14 or 21 or 23 or 36 or 42 or 45 or 50 or 56 => Loc.T("Finishing & Set pieces", "Dứt điểm & Bóng chết"),
        15 or 33 or 37 or 38 => Loc.T("Defence", "Phòng ngự"),
        48 or 49 => Loc.T("Career", "Sự nghiệp"),
        >= 0 and <= 60 => Loc.T("Other traits", "Đặc điểm khác"),
        _ => throw new ArgumentOutOfRangeException(nameof(bit)),
    };
}
