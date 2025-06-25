using NhapLieuTest;
using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

public static class FileHelper
{
    public static void SaveToFile(string filePath, ObservableCollection<TestRecord> records)
    {
        // Ghi đè toàn bộ file, mỗi dòng là 1 bản ghi, phân cách bằng '|'
        var sb = new StringBuilder();
        foreach (var r in records)
        {
            sb.AppendLine($"{r.STT}|{r.MaHang}|{r.PO}|{r.Lot}|{r.Tray}|{r.NguoiTest}|{r.TenMayTest}|{r.TriggerYield}|{r.TestPass}|{r.TestFail}|{r.SLQcKiem}|{r.ChenhLech}|{r.NgayNhap:yyyy-MM-dd}|{r.Yield}|{r.Comment}");
        }
        File.WriteAllText(filePath, sb.ToString());
    }

    public static ObservableCollection<TestRecord> LoadFromFile(string filePath)
    {
        var records = new ObservableCollection<TestRecord>();
        if (!File.Exists(filePath)) return records;

        foreach (var line in File.ReadLines(filePath))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var p = line.Split('|');
            if (p.Length < 14) continue;

            records.Add(new TestRecord
            {
                STT = int.TryParse(p[0], out var stt) ? stt : 0,
                MaHang = p[1],
                PO = p[2],
                Lot = p[3],
                Tray = p[4],
                NguoiTest = p[5],
                TenMayTest = p[6],
                TriggerYield = float.TryParse(p[7], out var trig) ? trig : 0,
                TestPass = int.TryParse(p[8], out var pass) ? pass : 0,
                TestFail = int.TryParse(p[9], out var fail) ? fail : 0,
                SLQcKiem = int.TryParse(p[10], out var qc) ? qc : 0,
                ChenhLech = int.TryParse(p[11], out var chenh) ? chenh : 0,
                NgayNhap = DateTime.TryParseExact(p[12], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var ngay) ? ngay : DateTime.Today,
                Yield = float.TryParse(p[13], out var y) ? y : 0,
                Comment = p.Length > 14 ? p[14] : string.Empty
            });
        }
        return records;
    }
}