using System;
using System.ComponentModel;

public class TestRecord : INotifyPropertyChanged
{
    public int STT { get; set; }
    public string MaHang { get; set; } = string.Empty;
    public string PO { get; set; } = string.Empty;
    public string Lot { get; set; }= string.Empty;
    public string Tray { get; set; } = string.Empty;
    public string NguoiTest { get; set; } = string.Empty;
    public string TenMayTest { get; set; } = string.Empty;
    //public float TriggerYield { get; set; }

    // public int TestPass { get; set; }
    public int TestFail { get; set; }
    //public int SLQcKiem { get; set; }
    // public int ChenhLech { get; set; }
    public DateTime NgayNhap { get; set; }

    public string Comment { get; set; } = string.Empty;// Thêm trường comment nếu cần
    public string SourceFile { get; set; }= string.Empty; // Lưu tên file nguồn để có thể xóa dòng sau này
    private bool _rowAlert;
    private float _yield;
    public float Yield
    {
        get => _yield;
        set
        {
            if (_yield != value)
            {
                _yield = value;
                OnPropertyChanged(nameof(Yield));
                OnPropertyChanged(nameof(RowAlert)); // thông báo rằng RowAlert cũng thay đổi
            }
        }
    }

    private float _triggerYield;
    public float TriggerYield
    {
        get => _triggerYield;
        set
        {
            if (_triggerYield != value)
            {
                _triggerYield = value;
                OnPropertyChanged(nameof(TriggerYield));
                OnPropertyChanged(nameof(RowAlert)); // thông báo rằng RowAlert cũng thay đổi
            }
        }
    }
    // Không cần backing field nếu chỉ tính toán:
    public bool RowAlert => Yield < TriggerYield;
    //public bool RowAlert
    //{
    //    get => _rowAlert;
    //    set
    //    {
    //        if (_rowAlert != value)
    //        {
    //            _rowAlert = value;
    //            OnPropertyChanged(nameof(RowAlert));
    //        }
    //    }
    //}

    private int _slQcKiem;
    private int _testPass;
    private int _chenhLech;

    public int SLQcKiem
    {
        get => _slQcKiem;
        set
        {
            if (_slQcKiem != value)
            {
                _slQcKiem = value;
                OnPropertyChanged(nameof(SLQcKiem));
            }
        }
    }

    public int TestPass
    {
        get => _testPass;
        set
        {
            if (_testPass != value)
            {
                _testPass = value;
                OnPropertyChanged(nameof(TestPass));
            }
        }
    }

    public int ChenhLech
    {
        get => _chenhLech;
        set
        {
            if (_chenhLech != value)
            {
                _chenhLech = value;
                OnPropertyChanged(nameof(ChenhLech));
            }
        }
    }
    public event PropertyChangedEventHandler PropertyChanged;
    protected void OnPropertyChanged(string propertyName) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    // Hàm chuyển thành dòng txt
    public string ToDataLine()
    {
        return $"{STT}|{MaHang}|{EscapeField(PO)}|{EscapeField(Lot)}|{Tray}|{NguoiTest}|{TenMayTest}|{TriggerYield}|{TestPass}|{TestFail}|{SLQcKiem}|{ChenhLech}|{NgayNhap:yyyy-MM-dd}|{Yield}|{EscapeField(Comment)}";
    }

    // Hàm parse từ dòng txt
    public static TestRecord Parse(string line)
    {
        var p = line.Split('|');
        return new TestRecord
        {
            STT = int.Parse(p[0]),
            MaHang = p[1],
            PO = p[2],
            Lot = p[3],
            Tray = p[4],
            NguoiTest = p[5],
            TenMayTest = p[6],
            TriggerYield = float.Parse(p[7]),
            TestPass = int.Parse(p[8]),
            TestFail = int.Parse(p[9]),
            SLQcKiem = int.Parse(p[10]),
            ChenhLech = int.Parse(p[11]),
            NgayNhap = DateTime.Parse(p[12]),
            Yield = float.Parse(p[13]),
            Comment = (p.Length > 14 ? UnescapeField(p[14]) : "")
        };
    }
    public static TestRecord Parse(string line, string sourceFile)
    {
        var record = Parse(line);
        record.SourceFile = sourceFile;
        return record;
    }

    private static string EscapeField(string value)
    {
        if (value == null) return "";
        return value.Replace("\n", "<newline>").Replace("\r", "");
    }
    private static string UnescapeField(string value)
    {
        if (value == null) return "";
        return value.Replace("<newline>", "\n");
    }
}

  
 