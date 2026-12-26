// LangTest.cs : the sentences of the program in the language of the player (src\Lang.cs with the real files of src\lang).
using System;
using System.Collections.Generic;
using System.Reflection;
using DeCheLan;

static partial class CoreTest
{
    static void Say(string vi, string want) { string got = Lang.T(vi); Check(got == want, "\"" + vi + "\" gives \"" + got + "\", expected \"" + want + "\""); }

    static void LanguageTest()
    {
        Check(Lang.Code == "vi" && Lang.T("Đang kiểm tra…") == "Đang kiểm tra…", "without a choice everything stays as it is built");
        List<KeyValuePair<string, string>> all = Lang.All();
        Check(all.Count >= 2 && all[0].Key == "vi" && all[0].Value == "Tiếng Việt" && all[1].Key == "en" && all[1].Value == "English", "every file is a language with its own name");
        Lang.Set("vi"); Say("Phòng của Quân", "Phòng của Quân"); Say("Cài đặt", "Cài đặt");
        Lang.Set("en"); Check(Lang.Code == "en", "English is on");
        Say("Phòng của Quân", "Quân's room"); Say("Phòng của Vàng", "Vàng's room");
        Say("Đang vào phòng Vui vẻ cuối tuần…", "Entering room Vui vẻ cuối tuần…");
        Say("1 trận trên máy này. Bấm vào trận để xem bảng thống kê.", "1 match on this PC. Click a match to see its statistics.");
        Say("5 trận trên máy này. Bấm vào trận để xem bảng thống kê.", "5 matches on this PC. Click a match to see its statistics.");
        Say("Hùng bị rớt mạng.", "Hùng lost the connection."); Say("Có người bị rớt mạng.", "Somebody lost the connection.");
        Say("Máy của An chưa nhận được bản lưu. Bấm Bắt đầu để gửi lại.", "An's PC has not received the save yet. Click Start to send it again.");
        Say("«Phòng của Nam»  ·  lưu lúc 23:45 hôm qua", "«Nam's room»  ·  saved yesterday 23:45");
        Say("Vàng", "Gold"); Say("vàng", "yellow");
        Say("Đã 35 giây, lần trước trên máy này mất 1 phút 37 giây.", "35 seconds so far, last time on this PC it took 1 min 37 s.");
        Say("Có bản lưu ở phút 12:30, chỉ mất 10 giây cuối. Cứ ở lại phòng, chủ phòng sẽ cho cả phòng chơi tiếp.", "There is a save at 12:30, only the last 10 seconds are lost. Stay in the room, the host will resume for everybody.");
        Say("Một câu của bản sau chưa có trong bảng", "Một câu của bản sau chưa có trong bảng");
        Say("", ""); Check(Lang.T(null) == null, "nothing stays nothing"); Say("172.29.1.5", "172.29.1.5");
        Lang.Set("xx"); Check(Lang.Code == "vi" && Lang.T("Cài đặt") == "Cài đặt", "unknown language: Vietnamese");
        Lang.Set("vi");
        Check(Lang.Country("fl=1\nip=1.2.3.4\nloc=VN\ntls=1\n") == "VN" && Lang.Country("loc=US\r\n") == "US" && Lang.Country("loc=XX\n") == null && Lang.Country("<html>") == null && Lang.Country(null) == null, "country of the address");
    }
}

/// <summary>Every sentence that came up in any of the tests has to be there in English too, put together as it is in the running program.</summary>
static class Sentences
{
    public static readonly HashSet<string> All = new HashSet<string>();
    static readonly Dictionary<Type, FieldInfo[]> Fields = new Dictionary<Type, FieldInfo[]>();

    public static void From(object o, int depth)
    {
        if (o == null || depth > 7) return;
        string s = o as string; if (s != null) { All.Add(s); return; }
        System.Collections.IEnumerable l = o as System.Collections.IEnumerable; if (l != null) { foreach (object x in l) From(x, depth + 1); return; }
        Type t = o.GetType(); if (t.IsPrimitive || t.IsEnum || t.Namespace != "DeCheLan") return;
        FieldInfo[] f; if (!Fields.TryGetValue(t, out f)) Fields[t] = f = Array.FindAll(t.GetFields(BindingFlags.Public | BindingFlags.Instance), delegate(FieldInfo x) { return !x.FieldType.IsPrimitive && !x.FieldType.IsEnum && x.FieldType != typeof(DateTime); });
        foreach (FieldInfo x in f) From(x.GetValue(o), depth + 1);
    }

    static readonly string[] OfTheFakes = { "Phòng thử", "Tối thứ sáu", "không", "thử", "Đã bật.", "Đang vào mục chơi mạng…", "Đã mở phòng trong game.", "Chờ tới lượt vào phòng trong game.", "Đã vào phòng trong game.",
        "Đang chơi.", "Đã đóng game.", "Game bị tắt đột ngột.", "Game đã tắt.", "Đang tạm dừng.", "Đã nạp bản lưu, đang tạm dừng." };

    public static void InEnglish()
    {
        Lang.Set("en"); int n = 0; string show = Environment.GetEnvironmentVariable("DCL_SENTENCES");
        foreach (string s in All)
        {
            if (!Lang.Vietnamese(s) || Array.IndexOf(OfTheFakes, s) >= 0 || s.StartsWith("số ", StringComparison.Ordinal)) continue;
            string en = Lang.T(s); n++;
            CoreTest.Check(!Array.Exists(en.Split(' ', '(', '«'), delegate(string w) { return w.Length > 0 && char.IsLower(w[0]) && Lang.Vietnamese(w); }), "not (all) English: " + s + "  ->  " + en);
            if (show != null) Console.WriteLine(s + "\n    " + en);
        }
        Lang.Set("vi"); CoreTest.Check(n > 100, "sentences seen in the tests: " + n);
        Console.WriteLine("  " + n + " sentences seen in English");
    }
}
