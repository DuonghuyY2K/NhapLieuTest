using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media.Media3D;

public static class DataFileHelper
{
    // Đọc toàn bộ file thành List<TestRecord>
    public static List<TestRecord> ReadAllRecords(string filePath)
    {
        var result = new List<TestRecord>();
        if (!File.Exists(filePath)) return result;
        foreach (var line in File.ReadLines(filePath))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;

            var rec = TestRecord.Parse(line);
            rec.SourceFile = filePath;        // ✅ thêm dòng này
            result.Add(rec);

        }
        return result;
    }

    // Ghi toàn bộ records ra file, mỗi dòng một record với ID ở đầu
    public static void SaveAllRecordsToFile(List<TestRecord> records, string filePath)
    {
        var lines = records.Select(r => r.ToDataLine());
        File.WriteAllLines(filePath, lines);
    }

    // Nếu cần cập nhật lại toàn bộ file dữ liệu (ghi đè lại file)
    public static void UpdateAllRecords(string filePath, List<TestRecord> updatedRecords)
    {
        SaveAllRecordsToFile(updatedRecords, filePath);
    }

    public static void DeleteRecordBySTT(TestRecord testRecord)
    {
        if (!File.Exists(testRecord.SourceFile))
            throw new FileNotFoundException("File không tồn tại", testRecord.SourceFile);
        // Đọc toàn bộ các dòng trong file
        var lines = File.ReadAllLines(testRecord.SourceFile).ToList();
        bool found = false;

        // Tìm dòng có STT cần xóa
        for (int i = 0; i < lines.Count; i++)
        {
            var fields = lines[i].Split('|'); // Giả sử các trường cách nhau bằng dấu |
            if (fields.Length > 0 && int.TryParse(fields[0], out int stt) && stt == testRecord.STT)
            {
                lines.RemoveAt(i); // Xóa dòng
                found = true;
                break;
            }
        }

        // Ghi lại file nếu đã xóa dòng
        if (found)
        {
            File.WriteAllLines(testRecord.SourceFile, lines);
        }
        else
        {
            throw new Exception($"Không tìm thấy dòng có STT = {testRecord.STT}");
        }
    }
    public static void EditRecordBySTT(TestRecord newRecord)
    {
        // Đọc tất cả dòng
        var lines = File.ReadAllLines(newRecord.SourceFile).ToList();
        bool found = false;

        for (int i = 0; i < lines.Count; i++)
        {
            // Giả sử Record.ToString() là dạng: STT|field1|field2|... hoặc bạn phải parse dòng ra Record để lấy STT
            var fields = lines[i].Split('|');
            if (fields.Length > 0 && int.TryParse(fields[0], out int stt) && stt == newRecord.STT)
            {
                // Thay thế dòng này bằng dữ liệu mới
                lines[i] = newRecord.ToDataLine();
                found = true;
                break;
            }
        }

        if (found)
        {
            File.WriteAllLines(newRecord.SourceFile, lines);
        }
        else
        {
            throw new Exception($"Không tìm thấy dòng có STT = {newRecord.STT}");
        }
    }
    public static void SafeAppendRecordToFile(TestRecord record, int retry = 3)
    {
        for (int i = 0; i < retry; i++)
        {
            try
            {
                
                using (var stream = new FileStream(record.SourceFile, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                using (var writer = new StreamWriter(stream))
                {
                    
                    writer.WriteLine(record.ToDataLine());
                }
                return; // thành công
            }
            catch (IOException)
            {
                System.Threading.Thread.Sleep(100); // chờ 100ms rồi thử lại
            }
        }
        throw new IOException("Không thể ghi file sau nhiều lần thử.");
    }
}