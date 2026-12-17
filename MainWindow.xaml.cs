using System;
using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Configuration;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;

namespace NhapLieuTest
{
    public partial class MainWindow : Window
    {
        private ObservableCollection<TestRecord> _records = new ObservableCollection<TestRecord>();
        private Dictionary<string, DateTime> fileLastWrite = new Dictionary<string, DateTime>();
        private FileSystemWatcher _fileWatcher;
        //private string filePath = "TestYieldData.txt";
        private DispatcherTimer _refreshTimer = new DispatcherTimer();
        private bool isEditing = false;
        private bool isFiltering = false;
        private bool isContextMenuActive = false;
        private string folderPath = ConfigurationManager.AppSettings["DataFolderPath"] ?? "Data"; // Đường dẫn thư mục lưu dữ liệu
        private string FolderPathMaHangYield = ConfigurationManager.AppSettings["MaHangYieldFile"] ?? "MaHangYield.csv"; // Đường dẫn file MaHangYield
        private string logFilePath = ConfigurationManager.AppSettings["LogFile"] ?? "Logfile.log";
        
        Dictionary<string, double> MaHangYieldDict = new Dictionary<string, double>();

        private bool FlagYield = false;
        private string _lastYieldAlertKey = string.Empty;
        private YieldAlertLevel _lastYieldAlertLevel = YieldAlertLevel.None;
        private string _yieldAlertSessionKey = string.Empty;
        private YieldAlertLevel _suppressedYieldAlertLevelForCurrentLot = YieldAlertLevel.None;
        private YieldAlertLevel _currentDisplayedYieldAlertLevel = YieldAlertLevel.None;
        private bool _isUpdatingYieldAlertSuppress = false;
        private readonly HashSet<string> _stopLineLogKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private string _lastInvalidMaHangAlert = string.Empty;
        private DateTime _lastInvalidMaHangAlertTime = DateTime.MinValue;

        private enum YieldAlertLevel
        {
            None = 0,
            Monitor = 1,
            Internal = 2,
            StopLine = 3
        }

        public MainWindow()
        {
            try
            {
                StartupLogger.Write("MainWindow constructor started.");
                StartupLogger.Write(
                    $"MainWindow config: DataFolderPath='{folderPath}' (exists={Directory.Exists(folderPath)}), MaHangYieldFile='{FolderPathMaHangYield}' (exists={File.Exists(FolderPathMaHangYield)}), LogFile='{logFilePath}'.");

                StartupLogger.Write("InitializeComponent begin.");
                InitializeComponent();
                StartupLogger.Write("InitializeComponent done.");

                txtTenMayTest.Text = Environment.UserName;
                dpFromDate.SelectedDate = DateTime.Today;
                dpToDate.SelectedDate = DateTime.Today;

                StartupLogger.Write("LoadAllFiles begin.");
                LoadAllFiles();// load Record
                StartupLogger.Write($"LoadAllFiles done. Records={_records.Count}.");

                StartupLogger.Write("InitWatcher begin.");
                InitWatcher();
                StartupLogger.Write("InitWatcher done.");

                dataGrid.ItemsSource = _records;
                var itemsSource = icSanLuongDetail.ItemsSource as IEnumerable;
                bool hasItems = false;

                if (itemsSource != null)
                {
                    var enumerator = itemsSource.GetEnumerator();
                    hasItems = enumerator.MoveNext();
                }

                popupSanLuong.IsOpen = hasItems;

                StartupLogger.Write("UpdateSanLuong begin.");
                UpdateSanLuong();
                StartupLogger.Write("UpdateSanLuong done.");

                StartupLogger.Write("LoadMaHangYield begin.");
                LoadMaHangYield();
                StartupLogger.Write($"LoadMaHangYield done. MaHangYieldCount={MaHangYieldDict.Count}.");

                StartupLogger.Write("LoadLotsFromFile begin.");
                LoadLotsFromFile(); // Tải danh sách Lot từ file
                StartupLogger.Write("LoadLotsFromFile done.");

                StartupLogger.Write("LoadMaHangfromFile begin.");
                LoadMaHangfromFile(); // Tải danh sách Mã hàng từ MaHangYield.csv
                StartupLogger.Write($"LoadMaHangfromFile done. ComboMaHangCount={cbMaHang.Items.Count}.");

                StartupLogger.Write("IniSortSTT begin.");
                IniSortSTT();
                StartupLogger.Write("IniSortSTT done.");

                StartupLogger.Write("IniListUser begin.");
                IniListUser();
                StartupLogger.Write("IniListUser done.");
                StartupLogger.Write("MainWindow constructor completed successfully.");
                
            }
            catch (Exception ex)
            {
                StartupLogger.Write("MainWindow constructor failed.", ex);
                File.AppendAllText(logFilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} - {ex}\n");
                MessageBox.Show(
                    $"Lỗi khởi tạo ứng dụng:\n{ex.Message}\n\nLog startup:\n{StartupLogger.LogPath}\n\nStackTrace:\n{ex.StackTrace}",
                    "Lỗi",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }
        private void InitWatcher()
        {
            _fileWatcher = new FileSystemWatcher(folderPath, "*.txt");
            _fileWatcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.CreationTime;
            _fileWatcher.Changed += OnDataFileChanged;
            _fileWatcher.Created += OnDataFileChanged;
            _fileWatcher.Deleted += OnDataFileChanged;
            _fileWatcher.Renamed += OnDataFileChanged;
            _fileWatcher.EnableRaisingEvents = true;
        }

        private void OnDataFileChanged(object sender, FileSystemEventArgs e)
        {
            Dispatcher.Invoke(() =>
            {
                // Nếu file còn tồn tại, thử đọc các dòng mới
                if (File.Exists(e.FullPath))
                {
                    string[] lines = null;
                    try
                    {
                        // Nên dùng FileShare.ReadWrite để giảm khả năng bị lock, hoặc retry nếu cần
                        using (var fs = new FileStream(e.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        using (var sr = new StreamReader(fs))
                        {
                            var list = new List<string>();
                            string line;
                            while ((line = sr.ReadLine()) != null)
                                list.Add(line);
                            lines = list.ToArray();
                        }
                    }
                    catch (IOException)
                    {
                        // Nếu file đang bị tiến trình khác giữ, hiển thị thông báo và KHÔNG xóa record cũ
                        MessageBox.Show($"File {e.FullPath} đang bị tiến trình khác sử dụng.\nDữ liệu sẽ được cập nhật sau khi file được mở lại.", "Cảnh báo", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return; // Không xóa record cũ, không load mới!
                    }

                    // Đọc file thành công → xóa record cũ rồi load lại record mới
                    for (int i = _records.Count - 1; i >= 0; i--)
                    {
                        if (_records[i].SourceFile == e.FullPath)
                            _records.RemoveAt(i);
                    }

                    foreach (var line in lines)
                    {
                        if (string.IsNullOrWhiteSpace(line)) continue;
                        try
                        {
                            var record = TestRecord.Parse(line, e.FullPath);
                            record.SourceFile = e.FullPath;
                            _records.Add(record);
                        }
                        catch (Exception ex)
                        {
                            File.AppendAllText(logFilePath, $"Lỗi:{e.FullPath} + {ex.Message} - Dòng: {line}\n");
                        }
                    }
                }

                // Làm mới lưới dữ liệu và các trường tổng
                UpdateYieldAll();
                UpdateSanLuong();
                RefreshTimer_Tick(this, EventArgs.Empty);
            });
        }

        private void LoadFileWithRetry(string filePath, string lot, int maxRetries = 5, int delayMs = 200)
        {
            Task.Run(() =>
            {
                for (int i = 0; i < maxRetries; i++)
                {
                    try
                    {
                        var lines = File.ReadAllLines(filePath);
                        // Khi đọc thành công, cập nhật dữ liệu ở UI thread
                        Dispatcher.Invoke(() => AddRecordsFromLines(lines, filePath));
                        return;
                    }
                    catch (IOException)
                    {
                        Thread.Sleep(delayMs);
                    }
                }

                // Nếu hết retries vẫn thất bại -> Thông báo và chạy nền đợi mở lại file
                Dispatcher.Invoke(() =>
                {
                    MessageBox.Show($"Có người đang kiểm soát file {filePath}, dữ liệu Lot {lot} sẽ được cập nhật sau.", "File bị khóa", MessageBoxButton.OK, MessageBoxImage.Information);
                });

                // Chạy nền, thử lại đến khi thành công (vòng lặp vô hạn, hoặc đặt thêm timeout nếu muốn)
                while (true)
                {
                    try
                    {
                        var lines = File.ReadAllLines(filePath);
                        Dispatcher.Invoke(() => AddRecordsFromLines(lines, filePath));
                        break;
                    }
                    catch (IOException)
                    {
                        Thread.Sleep(delayMs * 5); // Tăng thời gian chờ ở vòng lặp nền
                    }
                }
            });
        }

        // Hàm thêm record vào _records
        private void AddRecordsFromLines(IEnumerable<string> lines, string filePath)
        {
            foreach (var line in lines)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    var record = TestRecord.Parse(line, filePath);
                    record.SourceFile = filePath;
                    _records.Add(record);
                }
                catch (Exception ex)
                {
                    File.AppendAllText(logFilePath, $"Lỗi:{logFilePath} + {ex.Message} - Dòng: {line}\n");
                }
            }
        }

        private void IniListUser()
        {
            var nguoiTestList = _records.Select(r => r.NguoiTest).Distinct().ToList();
            cbNguoiTestFilter.Items.Clear();
            foreach (var nguoiTest in nguoiTestList)
            {
                cbNguoiTestFilter.Items.Add(nguoiTest);
            }
        }
        private void IniSortSTT()
        {
            if ( _records.Count > 0)
            {
                var view = CollectionViewSource.GetDefaultView(dataGrid.ItemsSource);
                view.SortDescriptions.Clear();
                view.SortDescriptions.Add(new SortDescription("STT", ListSortDirection.Ascending));
                view.Refresh();
                //dataGrid.Dispatcher.InvokeAsync(() =>
                //{
                //    dataGrid.ScrollIntoView(_records[_records.Count - 1]);
                //    // Optionally: chọn luôn dòng cuối
                //    // dataGrid.SelectedItem = _records[_records.Count - 1];
                //}, System.Windows.Threading.DispatcherPriority.Background);
                dataGrid.Dispatcher.InvokeAsync(() =>
                {
                    // Lấy item cuối cùng theo thứ tự hiển thị (sau sort)
                    var lastItem = view.Cast<object>().LastOrDefault();
                    if (lastItem != null)
                    {
                        dataGrid.ScrollIntoView(lastItem);
                        // dataGrid.SelectedItem = lastItem;
                    }
                }, System.Windows.Threading.DispatcherPriority.Background);
            }
        }
        private void RefreshTimer_Tick(object sender, EventArgs e)
        {
            if (isEditing) return;
            if (isContextMenuActive)                return;
            //LoadFromFile();
            //LoadAllFiles(); // Tải lại toàn bộ dữ liệu từ file
            UpdateYieldAll();
            UpdateSanLuong(); // Cập nhật sản lượng cho người test hiện tại
            if (dataGrid.CommitEdit())                dataGrid.ItemsSource = _records; // Hiển thị toàn bộ
            if (isFiltering && chkEnableFilter.IsChecked == true)
            {
                // btnFilter_Click(null, null); // Áp dụng lại filter, dataGrid chỉ hiển thị kết quả lọc
                btnFilter_Click(this, new RoutedEventArgs());
            }
            else
            {
                dataGrid.ItemsSource = _records; // Hiển thị toàn bộ
            }

            // Sau khi load xong, scroll xuống dòng cuối
            if (chkAutoRoll.IsChecked == true && _records.Count > 0)
            {
                var view = CollectionViewSource.GetDefaultView(dataGrid.ItemsSource);
                view.SortDescriptions.Clear();
                view.SortDescriptions.Add(new SortDescription("STT", ListSortDirection.Ascending));
                view.Refresh();
                //dataGrid.Dispatcher.InvokeAsync(() =>
                //{
                //    dataGrid.ScrollIntoView(_records[_records.Count - 1]);
                //    // Optionally: chọn luôn dòng cuối
                //    // dataGrid.SelectedItem = _records[_records.Count - 1];
                //}, System.Windows.Threading.DispatcherPriority.Background);
                dataGrid.Dispatcher.InvokeAsync(() =>
                {
                    // Lấy item cuối cùng theo thứ tự hiển thị (sau sort)
                    var lastItem = view.Cast<object>().LastOrDefault();
                    if (lastItem != null)
                    {
                        dataGrid.ScrollIntoView(lastItem);
                        // dataGrid.SelectedItem = lastItem;
                    }
                }, System.Windows.Threading.DispatcherPriority.Background);
            }

        }

        
       // Ví dụ đơn giản: xóa hết record liên quan file này, rồi add lại các record mới
        

        private void LoadLotsFromFile()
        {
            // Đọc file chứa danh sách Lot và cập nhật vào ComboBox
            cbLotFilter.Items.Clear();
            var lotList = _records.Select(r => r.Lot).Distinct().ToList();
            foreach (var lot in lotList)
            {
                cbLotFilter.Items.Add(lot);
            }
        }
        private void LoadMaHangfromFile()
        {
            cbMaHang.ItemsSource = MaHangYieldDict.Keys
                .Where(maHang => !string.IsNullOrWhiteSpace(maHang))
                .OrderBy(maHang => maHang)
                .ToList();
        }

        private void LoadMaHangYield()
        {
            try
            {
                if (!File.Exists(FolderPathMaHangYield))
                {
                    return;
                }

                var tempDict = new Dictionary<string, double>();
                var lines = ReadAllLinesWithSharedAccess(FolderPathMaHangYield);
                foreach (var line in lines.Skip(1)) // skip header
                {
                    var parts = line.Split(',');
                    if (parts.Length == 2 && double.TryParse(parts[1], out double yield))
                    {
                        tempDict[parts[0].Trim().ToUpper()] = yield;
                    }
                }

                MaHangYieldDict = tempDict;
            }
            catch (IOException ex)
            {
                File.AppendAllText(logFilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} - Không thể đọc MaHangYield file do đang được sử dụng: {FolderPathMaHangYield}\n{ex.Message}\n\n");
            }
            catch (UnauthorizedAccessException ex)
            {
                File.AppendAllText(logFilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} - Không có quyền truy cập MaHangYield file: {FolderPathMaHangYield}\n{ex.Message}\n\n");
            }
            catch (Exception ex)
            {
                File.AppendAllText(logFilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} - Lỗi đọc MaHangYield file: {FolderPathMaHangYield}\n{ex}\n\n");
            }
        }

        private static List<string> ReadAllLinesWithSharedAccess(string filePath)
        {
            var lines = new List<string>();

            using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var sr = new StreamReader(fs))
            {
                string line;
                while ((line = sr.ReadLine()) != null)
                {
                    lines.Add(line);
                }
            }

            return lines;
        }
        private void LoadAllFiles()
        {
            _records.Clear();
            foreach (var file in Directory.GetFiles(folderPath, "*.txt"))
            {
                foreach (var line in File.ReadAllLines(file))
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    try
                    {
                        var record = TestRecord.Parse(line,file);
                        record.SourceFile = file; // Lưu đường dẫn file nguồn
                        _records.Add(record);
                    }
                    catch (Exception ex)
                    {
                        // Ghi log dòng lỗi ra file/log/console để biết dòng nào bị lỗi
                        // string logFilePath = ConfigurationManager.AppSettings["LogFile"];
                        File.AppendAllText(logFilePath, $"Lỗi:{logFilePath} + {ex.Message} - Dòng: {line}\n");
                    }
                }
            }
            dataGrid.Items.Refresh();
        }

        //private Dictionary<string, DateTime> fileLastWrite = new Dictionary<string, DateTime>();

        


        //private void SaveToFilesByLot()
        //{
        //    var grouped = _records.GroupBy(r => r.Lot);
        //    foreach (var group in grouped)
        //    {
        //        string lotFile = Path.Combine(folderPath, $"{group.Key}.txt");
        //        DataFileHelper.SaveAllRecordsToFile(group.ToList(), lotFile);
        //    }
        //}
        //private void SaveToFilesByLot(string lot)
        //{
        //    // Lọc các record theo lot cần lưu
        //    var recordsOfLot = _records.Where(r => r.Lot == lot).ToList();
        //    //if (recordsOfLot.Count == 0) return; // Không có dữ liệu cho lot này
        //    string lotFile = Path.Combine(folderPath, $"{lot}.txt");
        //    DataFileHelper.SaveAllRecordsToFile(recordsOfLot, lotFile);
            
        //}
        private void SaveNewRecordtoFile(TestRecord record)
        {

            //record.SourceFile = Path.Combine(folderPath, $"{record.Lot}.txt");
            record.SourceFile = GetRecordFilePath(record.MaHang, record.Lot);
            DataFileHelper.SafeAppendRecordToFile(record);

        }



        private void BtnXacNhan_Click1(object sender, RoutedEventArgs e)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(cbMaHang.Text))
                {
                    MessageBox.Show("Vui lòng nhập Mã hàng.");
                    cbMaHang.Focus();
                    return;
                }
                if (!ValidateMaHangInput())
                {
                    return;
                }
                if (string.IsNullOrWhiteSpace(txtPO.Text))
                {
                    MessageBox.Show("Vui lòng nhập PO.");
                    txtPO.Focus();
                    return;
                }
                if (string.IsNullOrWhiteSpace(txtLot.Text))
                {
                    MessageBox.Show("Vui lòng nhập Lot.");
                    txtLot.Focus();
                    return;
                }
                if (string.IsNullOrWhiteSpace(txtNguoiTest.Text))
                {
                    MessageBox.Show("Vui lòng nhập Người test.");
                    txtNguoiTest.Focus();
                    return;
                }
                if (string.IsNullOrWhiteSpace(txtTray.Text))
                {
                    MessageBox.Show("Vui lòng nhập Tray.");
                    txtTray.Focus();
                    return;
                }
                if (string.IsNullOrWhiteSpace(txtTestPass.Text))
                {
                    MessageBox.Show("Vui lòng nhập Số lượng Pass.");
                    txtTestPass.Focus();
                    return;
                }
                if (string.IsNullOrWhiteSpace(txtTestFail.Text))
                {
                    MessageBox.Show("Vui lòng nhập Test Fail.");
                    txtTestFail.Focus();
                    return;
                }
                float triggerYield = 0;
                if (!TryParsePercentage(txtTriggerYield.Text, out triggerYield))
                {
                    MessageBox.Show("Giá trị Trigger Yield không hợp lệ! Vui lòng nhập số thực.");
                    txtTriggerYield.Focus();
                    return;
                }



                int testPass = int.Parse(txtTestPass.Text);
                int testFail = int.Parse(txtTestFail.Text);
                int slQcKiem = int.Parse(txtSLQcKiem.Text);
                int chenhLech = slQcKiem - (testPass);
                

                // Tạo STT mới
                int newSTT = _records.Any() ? _records.Max(x => x.STT) + 1 : 1;

                var record = new TestRecord
                {
                    STT = newSTT,
                    MaHang = cbMaHang.Text.Trim().ToUpper(),
                    PO = txtPO.Text.Trim(),
                    Lot = txtLot.Text.Trim(),
                    Tray = txtTray.Text.Trim(),
                    NguoiTest = txtNguoiTest.Text.Trim(),
                    TenMayTest = txtTenMayTest.Text.Trim(),
                    TriggerYield = triggerYield,
                    TestPass = testPass,
                    TestFail = testFail,
                    SLQcKiem = slQcKiem,
                    ChenhLech = chenhLech,
                    NgayNhap = DateTime.Now,
                    Yield = 0,  // Sẽ cập nhật đúng sau!,
                    //SourceFile = Path.Combine(folderPath, $"{txtLot.Text.Trim()}.txt"),// Lưu đường dẫn file nguồn
                    SourceFile = GetRecordFilePath(cbMaHang.Text.Trim().ToUpper(), txtLot.Text.Trim()),
                    Comment = txtGhiChu.Text.Trim()
                    
                };
                
                _records.Add(record);
                record.Yield = UpdateYieldTillCurrentRow(record);
                // Cập nhật lại yield cho tất cả các dòng cùng Lot & Ngày

                UpdateYieldAll();
                //SaveToFilesByLot(txtLot.Text);
                SaveNewRecordtoFile(record);
               
                //dataGrid.Items.Refresh();
                //LoadMaHangYield();
                //LoadLotsFromFile(); // Tải danh sách Lot từ file vào cbLotFilter

                //ClearInput();

                //LoadMahangtoFile(record.MaHang);// load trigge yield
                txtTray.Focus(); // Đặt con trỏ vào ô Tray để nhập tiếp
                //RefreshTimer_Tick(null, null);
                RefreshTimer_Tick(this, EventArgs.Empty); // Cập nhật lại sản lượng và các trường tổng
            }
            catch (Exception ex)
            {
                File.AppendAllText(logFilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} - {ex.Message}\n{ex.StackTrace}\n\n");
                MessageBox.Show("Lỗi nhập dữ liệu: " + ex.Message);
            }
        }

        private void BtnXacNhan_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // Kiểm tra các trường bắt buộc
                if (string.IsNullOrWhiteSpace(cbMaHang.Text))
                {
                    MessageBox.Show("Vui lòng nhập Mã hàng.");
                    cbMaHang.Focus();
                    return;
                }
                if (!ValidateMaHangInput())
                {
                    return;
                }
                if (string.IsNullOrWhiteSpace(txtPO.Text))
                {
                    MessageBox.Show("Vui lòng nhập PO.");
                    txtPO.Focus();
                    return;
                }
                if (string.IsNullOrWhiteSpace(txtLot.Text))
                {
                    MessageBox.Show("Vui lòng nhập Lot.");
                    txtLot.Focus();
                    return;
                }
                if (string.IsNullOrWhiteSpace(txtNguoiTest.Text))
                {
                    MessageBox.Show("Vui lòng nhập Người test.");
                    txtNguoiTest.Focus();
                    return;
                }
                if (string.IsNullOrWhiteSpace(txtTray.Text))
                {
                    MessageBox.Show("Vui lòng nhập Tray.");
                    txtTray.Focus();
                    return;
                }
                if (string.IsNullOrWhiteSpace(txtTestPass.Text))
                {
                    MessageBox.Show("Vui lòng nhập Số lượng Pass.");
                    txtTestPass.Focus();
                    return;
                }
                if (string.IsNullOrWhiteSpace(txtTestFail.Text))
                {
                    MessageBox.Show("Vui lòng nhập Test Fail.");
                    txtTestFail.Focus();
                    return;
                }
                if (string.IsNullOrWhiteSpace(txtSLQcKiem.Text))
                {
                    MessageBox.Show("Vui lòng nhập Số lượng QC kiểm.");
                    txtSLQcKiem.Focus();
                    return;
                }

                // Kiểm tra số hợp lệ
                if (!int.TryParse(txtTestPass.Text, out int testPass) || testPass < 0)
                {
                    MessageBox.Show("Số lượng Pass phải là số nguyên >= 0.");
                    txtTestPass.Focus();
                    return;
                }
                if (!int.TryParse(txtTestFail.Text, out int testFail) || testFail < 0)
                {
                    MessageBox.Show("Số lượng Fail phải là số nguyên >= 0.");
                    txtTestFail.Focus();
                    return;
                }
                if (!int.TryParse(txtSLQcKiem.Text, out int slQcKiem) || slQcKiem < 0)
                {
                    MessageBox.Show("Số lượng QC kiểm phải là số nguyên >= 0.");
                    txtSLQcKiem.Focus();
                    return;
                }

                // Kiểm tra TriggerYield hợp lệ
                float triggerYield = 0;
                if (!TryParsePercentage(txtTriggerYield.Text, out triggerYield))
                {
                    MessageBox.Show("Giá trị Trigger Yield không hợp lệ! Vui lòng nhập số thực.");
                    txtTriggerYield.Focus();
                    return;
                }
                if (triggerYield < 0 || triggerYield > 100)
                {
                    MessageBox.Show("Trigger Yield phải nằm trong khoảng 0 - 100.");
                    txtTriggerYield.Focus();
                    return;
                }

                // Kiểm tra logic số học
                if (testPass > slQcKiem)
                {
                    MessageBox.Show("Số lượng Pass không được lớn hơn số lượng QC kiểm.");
                    txtTestPass.Focus();
                    return;
                }

                int chenhLech = slQcKiem - testPass;

                // Tạo STT mới
                int newSTT = _records.Any() ? _records.Max(x => x.STT) + 1 : 1;

                var record = new TestRecord
                {
                    STT = newSTT,
                    MaHang = cbMaHang.Text.Trim().ToUpper(),
                    PO = txtPO.Text.Trim(),
                    Lot = txtLot.Text.Trim(),
                    Tray = txtTray.Text.Trim(),
                    NguoiTest = txtNguoiTest.Text.Trim(),
                    TenMayTest = txtTenMayTest.Text.Trim(),
                    TriggerYield = triggerYield,
                    TestPass = testPass,
                    TestFail = testFail,
                    SLQcKiem = slQcKiem,
                    ChenhLech = chenhLech,
                    NgayNhap = DateTime.Now,
                    Yield = 0,  // Sẽ cập nhật đúng sau!
                    SourceFile = Path.Combine(folderPath, $"{txtLot.Text.Trim()}.txt"),
                    Comment = txtGhiChu.Text.Trim()
                };

                _records.Add(record);
                record.Yield = UpdateYieldTillCurrentRow(record);
                UpdateYieldAll();
                SaveNewRecordtoFile(record);

                txtTray.Focus();
                RefreshTimer_Tick(this, EventArgs.Empty);
                // Sau khi thêm thành công, xóa trắng các trường nhập (nếu muốn)
                // ClearInput();
            }
            catch (Exception ex)
            {
                File.AppendAllText(logFilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} - {ex.Message}\n{ex.StackTrace}\n\n");
                MessageBox.Show("Lỗi nhập dữ liệu: " + ex.Message);
            }
        }
        // Hàm cập nhật yield thực tế cho toàn bộ các dòng cùng Lot/ngày
        //private void LoadMahangtoFile(string mahang)
        //{
        //    string maHang = cbMaHang.Text.Trim();
        //    bool exists = false;

        //    // Nếu ItemsSource là List<string> hoặc ObservableCollection<string>
        //    var itemsSource = cbMaHang.ItemsSource as IEnumerable<string>;

        //    if (itemsSource != null)
        //    {
        //        exists = itemsSource.Contains(maHang);
        //    }
        //    else
        //    {
        //        // Nếu ItemsSource không phải là IEnumerable<string> thì kiểm tra trong Items
        //        foreach (var item in cbMaHang.Items)
        //        {
        //            if (item != null && item.ToString().Equals(maHang, StringComparison.OrdinalIgnoreCase)) // Fix: Ensure item is not null before calling ToString()
        //            {
        //                exists = true;
        //                break;
        //            }
        //        }
        //    }

        //    if (!exists && !string.IsNullOrEmpty(maHang))
        //    {
        //        // Ghi thêm mã hàng vào file mã hàng.txt

        //        using (StreamWriter sw = File.AppendText(FileListMahang))
        //        {
        //            sw.WriteLine(maHang);
        //        }
        //    }
        //}
        /// <summary>
        /// Cập nhật yield cho các bản ghi cùng Lot, cùng ngày, từ đầu ngày đến bản ghi hiện tại (theo STT)
        /// </summary>
        private float UpdateYieldTillCurrentRow(TestRecord currentRow)
        {
            // Lấy các dòng cùng Lot, cùng ngày, có STT <= currentRow.STT (giả sử STT là thứ tự tăng dần, duy nhất mỗi dòng)
            var group = _records
                .Where(r => r.Lot == currentRow.Lot && r.NgayNhap.Date == currentRow.NgayNhap.Date && r.STT <= currentRow.STT)
                .OrderBy(r => r.STT)
                .ToList();

            int totalPass = group.Sum(r => r.TestPass);
            int totalFail = group.Sum(r => r.TestFail);

            int total = totalPass + totalFail;
            float yield = (total > 0) ? (float)totalPass / total * 100 : 0;

            return yield;
        }

        private void UpdateYieldFromStt(string lot, DateTime ngayNhap, int startStt)
        {
            // Lấy tất cả dòng cùng Lot, Ngày, và STT >= startStt, sắp xếp STT tăng dần
            var group = _records
                .Where(r => r.Lot == lot && r.NgayNhap.Date == ngayNhap.Date && r.STT >= startStt)
                .OrderBy(r => r.STT)
                .ToList();

            // Lấy tổng Pass/Fail của các dòng trước startStt để làm mốc
            int totalPass = _records
                .Where(r => r.Lot == lot && r.NgayNhap.Date == ngayNhap.Date && r.STT < startStt)
                .Sum(r => r.TestPass);

            int totalFail = _records
                .Where(r => r.Lot == lot && r.NgayNhap.Date == ngayNhap.Date && r.STT < startStt)
                .Sum(r => r.TestFail);

            // Cộng dồn và tính yield cho từng dòng từ startStt trở đi
            foreach (var r in group)
            {
                totalPass += r.TestPass;
                totalFail += r.TestFail;
                int total = totalPass + totalFail;
                r.Yield = (total > 0) ? (float)totalPass / total * 100 : 0;
                DataFileHelper.EditRecordBySTT(r); // Cập nhật lại file tương ứng
            }
        }

        public int TinhTongHangPassTrongNgay(string nguoiTest, DateTime ngay)
        {
            return _records
                .Where(r => r.NguoiTest == nguoiTest && r.NgayNhap.Date == ngay.Date)
                .Sum(r => r.TestPass);
        }
        public int TinhTongHangFailTrongNgay(string nguoiTest, DateTime ngay)
        {
            return _records
                .Where(r => r.NguoiTest == nguoiTest && r.NgayNhap.Date == ngay.Date)
                .Sum(r => r.TestFail);
        }
        private void ClearInput()
        {
            //cbMaHang.Text = "";
            //txtPO.Text = "";
            //txtLot.Text = "";
            txtTray.Text = "";
            //txtNguoiTest.Text = "";
            txtTestPass.Text = "100";
            txtTestFail.Text = "0";
            txtSLQcKiem.Text = "100";
            txtChenhLech.Text = "";
            //txtTriggerYield.Text = "";
        }

        // Xóa hàng: click chuột phải, chọn xóa
        private void dataGrid_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Delete)
            {
                var selItems = dataGrid.SelectedItems.Cast<TestRecord>().ToList();
                if (selItems.Count > 0 && MessageBox.Show("Bạn có chắc chắn xóa các dòng này?", "Xác nhận", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                {
                    foreach (var item in selItems) _records.Remove(item);
                    //SaveToFile();
                    UpdateYieldAll();
                }
            }
        }
        // Khi kết thúc chỉnh sửa dòng (hoặc cell)

        // Sửa trực tiếp cell
        private void dataGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
        {
            isEditing = true;
            if (e.EditAction == DataGridEditAction.Commit)
            {
                var row = e.Row.Item as TestRecord;
                if (row != null)
                {
                    // Lấy giá trị mới nếu đang sửa cột SLQcKiem
                    var column = e.Column as DataGridBoundColumn;
                    if (column == null) return;
                    
                        var bindingPath = (column.Binding as System.Windows.Data.Binding)?.Path.Path;
                    var el = e.EditingElement as TextBox;
                    if (el == null || bindingPath == null) return;
                    string newValue = el.Text;
                    bool isValid = true;
                    string errMsg = "";
                    
                    // Kiểm tra kiểu dữ liệu theo từng trường
                    // xử lý riêng trường hợp Lot
                    string oldLot = row.Lot; // Lưu lại giá trị Lot cũ

                    // Lưu lại giá trị cũ trước khi sửa
                    string oldValue = "";
                    switch (bindingPath)
                    {
                        case "Lot": oldValue = row.Lot; break;
                        case "TestPass": oldValue = row.TestPass.ToString(); break;
                        case "TestFail": oldValue = row.TestFail.ToString(); break;
                        case "SLQcKiem": oldValue = row.SLQcKiem.ToString(); break;
                        //case "Yield": oldValue = row.Yield.ToString(); break;
                        case "TriggerYield": oldValue = row.TriggerYield.ToString(); break;
                        case "PO": oldValue = row.PO; break;
                        case "Tray": oldValue = row.Tray; break;
                        case "Mahang": oldValue = row.MaHang; break;



                        // Thêm các trường khác nếu cần
                        default: break;
                    }

                    bool fileKeyChanged = false;
                    string oldMaHang = row.MaHang;
                    

                    if (bindingPath == "Lot" && oldLot != newValue)
                    {
                        fileKeyChanged = true;
                    }
                    else if (bindingPath == "MaHang" && !string.Equals(oldMaHang, newValue, StringComparison.OrdinalIgnoreCase))
                    {
                        fileKeyChanged = true;
                    }

                    if (fileKeyChanged)
                    {
                        DataFileHelper.DeleteRecordBySTT(row); // xóa ở file cũ

                        if (bindingPath == "Lot")
                            row.Lot = newValue.Trim();
                        else if (bindingPath == "MaHang")
                            row.MaHang = newValue.Trim().ToUpper();

                        row.SourceFile = GetRecordFilePath(row.MaHang, row.Lot);
                        DataFileHelper.SafeAppendRecordToFile(row);
                    }
                    else
                    {
                        switch (bindingPath)
                        {
                            case "STT":
                               
                            case "ChenhLech":
                            case "TenMayTest":
                                // Không cho sửa, nhưng đã IsReadOnly nên không cần xử lý gì
                                isValid = true;
                                break;
                            case "TestPass":
                                if (int.TryParse(el.Text, out int pass))

                                {
                                    row.TestPass = pass;
                                    FlagYield = true;
                                }
                                break;

                            case "PO":
                                if (!int.TryParse(el.Text, out int po))
                                {
                                    isValid = false;
                                    errMsg = $"{column.Header}: Chỉ được nhập số nguyên!";
                                }   
                                else
                                {
                                    row.PO = po.ToString();
                                }    
                                
                                break;

                            case "TestFail":
                                if (!int.TryParse(el.Text, out int fail))
                                {
                                    isValid = false;
                                    errMsg = $"{column.Header}: Chỉ được nhập số nguyên!";
                                }
                                else
                                {
                                    row.TestFail = fail;
                                    FlagYield = true;
                                }    
                                break;
                            case "SLQcKiem":
                                if (!int.TryParse(newValue, out int SLKP))
                                {
                                    isValid = false;
                                    errMsg = $"{column.Header}: Chỉ được nhập số nguyên!";
                                }
                                else
                                {
                                    row.SLQcKiem = SLKP;
                                }
                                break;

                            case "TriggerYield":
                            case "Yield":
                                if (!float.TryParse(newValue, out _))
                                {
                                    isValid = false;
                                    errMsg = $"{column.Header}: Chỉ được nhập số thực!";
                                }
                                break;


                            case "NgayNhap":
                                if (!DateTime.TryParse(newValue, out _))
                                {
                                    isValid = false;
                                    errMsg = $"{column.Header}: Định dạng ngày không hợp lệ!";
                                }
                                break;

                            case "Comment":
                                row.Comment = newValue; // Cập nhật comment
                                break;
                            // Các trường string còn lại không cần kiểm tra gì thêm
                            default:
                                
                                break;

                        }

                        if (!isValid)
                        {
                            MessageBox.Show(errMsg, "Lỗi nhập liệu", MessageBoxButton.OK, MessageBoxImage.Warning);
                            // Hủy thay đổi, trả về giá trị cũ
                            e.Cancel = true;
                            // Nếu dùng CellEditEnding, cần Refresh lại để rollback
                            //(sender as DataGrid).CancelEdit(DataGridEditingUnit.Cell);
                            (sender as DataGrid)?.CancelEdit(DataGridEditingUnit.Cell);
                        }
                        // Tính lại các giá trị phụ thuộc
                        // Sau khi cập nhật:
                        if (bindingPath != "Comment" && oldValue != newValue )
                        {   if (bindingPath == "SLQcKiem" && oldValue != "0")
                            { }
                            else
                            {
                                string logMsg = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {bindingPath}: {oldValue} -> {newValue}";
                                if (!string.IsNullOrWhiteSpace(row.Comment))
                                    row.Comment += "<newline>";
                                row.Comment += logMsg;
                            }
                        }

                        row.ChenhLech = row.SLQcKiem - row.TestPass;

                        //row.Yield = UpdateYieldForLotByDate(row.Lot, row.NgayNhap);
                        if (FlagYield == true)
                        {
                            UpdateYieldFromStt(row.Lot, row.NgayNhap, row.STT);
                            FlagYield = false;
                        }
                        DataFileHelper.EditRecordBySTT(row);
                        UpdateYieldAll();
                    }
                    


                }

            }
            
        }
        private string GetPropertyValueAsString(TestRecord row, string propertyName)
        {
            var prop = typeof(TestRecord).GetProperty(propertyName);
            if (prop != null)
            {
                var val = prop.GetValue(row);
                return val?.ToString() ?? "";
            }
            return "";
        }
        private float UpdateYieldForLotByDate(string lot, DateTime ngay)
        {
             
            var group = _records.Where(r => r.NgayNhap.Date == ngay.Date && r.Lot == lot).ToList();
            
            int totalPass = group.Sum(r => r.TestPass);
            int totalFail= group.Sum(r => r.TestFail);
            int total = totalPass+ totalFail;
            float yield = (total > 0) ? (float)totalPass / total * 100 : 0;
            // Cập nhật lại trường Yield cho tất cả các dòng thuộc lot/ngày này
            //foreach (var record in group)
            //record.RowAlert = yield < record.TriggerYield;

            
            return yield;
 
        }

        private bool HasYieldDataForLotByDate(string lot, DateTime ngay)
        {
            if (string.IsNullOrWhiteSpace(lot))
            {
                return false;
            }

            return _records.Any(r =>
                r.NgayNhap.Date == ngay.Date &&
                string.Equals(r.Lot, lot, StringComparison.OrdinalIgnoreCase) &&
                (r.TestPass + r.TestFail) > 0);
        }

        private void UpdateSanLuong()
        {
            // Cập nhật số lượng sản lượng cho người test hiện tại
            string nguoiTest = txtNguoiTest.Text.Trim();
            DateTime dateTime = (DateTime)dpFromDate.SelectedDate;
            string strDate = dateTime.ToString("yyyy-MM-dd");
            if (string.IsNullOrWhiteSpace(nguoiTest))
            {
                txtSanLuongTheoNgay.Text = "0";
                return;
            }
            int slPass = TinhTongHangPassTrongNgay(nguoiTest, dateTime);
            int slFail = TinhTongHangFailTrongNgay(nguoiTest, dateTime);
            txtSanLuongTheoNgay.Text = slPass.ToString();
            txtSanLuongFailTheoNgay.Text = slFail.ToString();
            LabelSanLuong.Text = $"Sản lượng Test \n{nguoiTest} Ngày: {strDate}";
        }
        // Cập nhật yield tổng của từng Lot theo ngày (và hiển thị yield thực tế)
        private void UpdateYieldAll()
        {
            // Có thể nhóm dữ liệu theo Lot + Ngày và tính yield tổng, ví dụ:
            var today = DateTime.Today;
            string todayString = DateTime.Today.ToString("yyyy-MM-dd"); // "2025-05-26"
            var lot = txtLot.Text.Trim();
            SyncYieldAlertLotSession(lot, today);
            float yield = UpdateYieldForLotByDate(lot, today);
            bool hasYieldData = HasYieldDataForLotByDate(lot, today);
            txtYieldThucTe.Text = yield.ToString("F2") + " %";
            LabelYield.Text = $"Yield thực tế \nLot {lot} - {todayString}";

            if (!hasYieldData)
            {
                bdYieldThucTe.Background = new SolidColorBrush(Colors.LightGray);
                ResetDisplayedYieldAlert();
                HideYieldAlertPanel();
                return;
            }

            // Lấy giá trị trigger yield (nên kiểm tra hợp lệ trước khi parse)
            float triggerYield = 0f;
            TryParsePercentage(txtTriggerYield.Text, out triggerYield);
            var alertLevel = GetYieldAlertLevel(yield, triggerYield);

            if (triggerYield <= 0f)
            {
                bdYieldThucTe.Background = new SolidColorBrush(Colors.LightGray);
            }
            else if (alertLevel == YieldAlertLevel.StopLine)
            {
                bdYieldThucTe.Background = new SolidColorBrush(Colors.IndianRed);
            }
            else if (alertLevel == YieldAlertLevel.Internal)
            {
                bdYieldThucTe.Background = new SolidColorBrush(Color.FromRgb(255, 248, 225));
            }
            else
            {
                bdYieldThucTe.Background = new SolidColorBrush(Color.FromRgb(67, 160, 71));
            }

            ShowYieldAlertIfNeeded(lot, today, yield, triggerYield, alertLevel);

        }

        private bool TryParsePercentage(string text, out float value)
        {
            string normalizedText = (text ?? string.Empty).Trim();
            normalizedText = normalizedText.Replace("%", string.Empty);
            normalizedText = normalizedText.Replace(" ", string.Empty);
            normalizedText = normalizedText.Replace(",", ".");

            if (string.IsNullOrWhiteSpace(normalizedText))
            {
                value = 0;
                return false;
            }

            return float.TryParse(normalizedText, NumberStyles.Any, CultureInfo.InvariantCulture, out value);
        }

        private YieldAlertLevel GetYieldAlertLevel(float yield, float triggerYield)
        {
            if (triggerYield <= 0)
            {
                return YieldAlertLevel.None;
            }

            float gap = triggerYield - yield;
            if (gap > 0f && gap < 5f)
            {
                return YieldAlertLevel.Monitor;
            }

            if (gap > 7f)
            {
                return YieldAlertLevel.StopLine;
            }

            if (gap >= 5f)
            {
                return YieldAlertLevel.Internal;
            }

            return YieldAlertLevel.None;
        }

        private void ShowYieldAlertIfNeeded(string lot, DateTime ngay, float yield, float triggerYield, YieldAlertLevel alertLevel)
        {
            string normalizedLot = (lot ?? string.Empty).Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(normalizedLot))
            {
                ResetDisplayedYieldAlert();
                HideYieldAlertPanel();
                return;
            }

            if (alertLevel == YieldAlertLevel.None)
            {
                ResetDisplayedYieldAlert();
                HideYieldAlertPanel();
                return;
            }

            string alertKey = $"{ngay:yyyyMMdd}|{normalizedLot}";
            string maHang = ResolveAlertMaHang(normalizedLot, ngay);
            if (alertLevel == YieldAlertLevel.StopLine)
            {
                WriteStopLineLogOnce(maHang, normalizedLot, ngay, yield, triggerYield);
            }

            if (alertLevel <= _suppressedYieldAlertLevelForCurrentLot)
            {
                HideYieldAlertPanel();
                _lastYieldAlertKey = alertKey;
                _lastYieldAlertLevel = alertLevel;
                return;
            }

            string lotLabel = $"Lot {normalizedLot}";
            string title;
            string message;

            if (alertLevel == YieldAlertLevel.StopLine)
            {
                title = "Báo ngừng line";
                message = $"{lotLabel} có Yield thấp hơn Trigger Yield trên 7%. Yield hiện tại: {yield:F2}% | Trigger Yield: {triggerYield:F2}%.";
            }
            else if (alertLevel == YieldAlertLevel.Internal)
            {
                title = "Báo nội bộ";
                message = $"{lotLabel} có Yield thấp hơn Trigger Yield từ 5% đến 7%. Yield hiện tại: {yield:F2}% | Trigger Yield: {triggerYield:F2}%.";
            }
            else
            {
                title = "Tiếp tục theo dõi";
                message = $"{lotLabel}: Vượt Trigger Yield dưới 5%. SX/QC tự kiểm tra vấn đề để kiểm soát. Yield hiện tại: {yield:F2}% | Trigger Yield: {triggerYield:F2}%.";
            }

            ShowYieldAlertPanel(title, message, alertLevel);
            _lastYieldAlertKey = alertKey;
            _lastYieldAlertLevel = alertLevel;
        }

        private string ResolveAlertMaHang(string lot, DateTime ngay)
        {
            string currentMaHang = (cbMaHang.Text ?? string.Empty).Trim().ToUpperInvariant();
            if (!string.IsNullOrWhiteSpace(currentMaHang))
            {
                return currentMaHang;
            }

            return _records
                .Where(r => r.NgayNhap.Date == ngay.Date && string.Equals(r.Lot, lot, StringComparison.OrdinalIgnoreCase))
                .Select(r => (r.MaHang ?? string.Empty).Trim().ToUpperInvariant())
                .FirstOrDefault(maHang => !string.IsNullOrWhiteSpace(maHang))
                ?? "UNKNOWN";
        }

        private void WriteStopLineLogOnce(string maHang, string lot, DateTime ngay, float yield, float triggerYield)
        {
            string safeMaHang = SanitizeFilePart((maHang ?? string.Empty).Trim().ToUpperInvariant());
            if (string.IsNullOrWhiteSpace(safeMaHang))
            {
                safeMaHang = "UNKNOWN";
            }

            string logKey = $"{safeMaHang}|{ngay:yyyyMMdd}|{lot}";
            if (_stopLineLogKeys.Contains(logKey))
            {
                return;
            }

            try
            {
                string logDirectory = Path.GetDirectoryName(logFilePath);
                if (string.IsNullOrWhiteSpace(logDirectory))
                {
                    logDirectory = AppDomain.CurrentDomain.BaseDirectory;
                }

                Directory.CreateDirectory(logDirectory);

                string stopLineLogPath = Path.Combine(logDirectory, $"{safeMaHang}_{ngay:yyyy-MM-dd}.log");
                float gap = triggerYield - yield;
                string logLine = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} | MaHang: {safeMaHang} | Lot: {lot} | Yield: {yield:F2}% | Trigger Yield: {triggerYield:F2}% | Chenh lech: {gap:F2}% | Trang thai: Bao ngung line";

                File.AppendAllText(stopLineLogPath, logLine + Environment.NewLine);
                _stopLineLogKeys.Add(logKey);
            }
            catch (Exception ex)
            {
                File.AppendAllText(logFilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} - Loi ghi stop line log: {ex.Message}\n{ex.StackTrace}\n\n");
            }
        }

        private void SyncYieldAlertLotSession(string lot, DateTime ngay)
        {
            string normalizedLot = (lot ?? string.Empty).Trim().ToUpperInvariant();
            string sessionKey = $"{ngay:yyyyMMdd}|{normalizedLot}";
            if (sessionKey == _yieldAlertSessionKey)
            {
                return;
            }

            _yieldAlertSessionKey = sessionKey;
            _suppressedYieldAlertLevelForCurrentLot = YieldAlertLevel.None;
            _currentDisplayedYieldAlertLevel = YieldAlertLevel.None;
            ResetDisplayedYieldAlert();
            SetYieldAlertSuppressCheckbox(false);
            HideYieldAlertPanel();
        }

        private void ResetDisplayedYieldAlert()
        {
            _lastYieldAlertKey = string.Empty;
            _lastYieldAlertLevel = YieldAlertLevel.None;
        }

        private void ShowYieldAlertPanel(string title, string message, YieldAlertLevel alertLevel)
        {
            if (bdYieldAlertPanel == null || txtYieldAlertTitle == null || txtYieldAlertMessage == null)
            {
                return;
            }

            _currentDisplayedYieldAlertLevel = alertLevel;
            txtYieldAlertTitle.Text = title;
            txtYieldAlertMessage.Text = message;
            SetYieldAlertSuppressCheckbox(false);
            UpdateYieldAlertSuppressCheckboxContent(alertLevel);

            if (alertLevel == YieldAlertLevel.StopLine)
            {
                bdYieldAlertPanel.Background = new SolidColorBrush(Color.FromRgb(255, 235, 238));
                bdYieldAlertPanel.BorderBrush = new SolidColorBrush(Color.FromRgb(229, 57, 53));
                txtYieldAlertTitle.Foreground = new SolidColorBrush(Color.FromRgb(183, 28, 28));
                txtYieldAlertMessage.Foreground = new SolidColorBrush(Color.FromRgb(95, 15, 15));
            }
            else if (alertLevel == YieldAlertLevel.Internal)
            {
                bdYieldAlertPanel.Background = new SolidColorBrush(Color.FromRgb(255, 248, 225));
                bdYieldAlertPanel.BorderBrush = new SolidColorBrush(Color.FromRgb(255, 179, 0));
                txtYieldAlertTitle.Foreground = new SolidColorBrush(Color.FromRgb(143, 110, 0));
                txtYieldAlertMessage.Foreground = new SolidColorBrush(Color.FromRgb(94, 67, 0));
            }
            else
            {
                bdYieldAlertPanel.Background = new SolidColorBrush(Color.FromRgb(232, 245, 233));
                bdYieldAlertPanel.BorderBrush = new SolidColorBrush(Color.FromRgb(76, 175, 80));
                txtYieldAlertTitle.Foreground = new SolidColorBrush(Color.FromRgb(27, 94, 32));
                txtYieldAlertMessage.Foreground = new SolidColorBrush(Color.FromRgb(46, 125, 50));
            }

            bdYieldAlertPanel.Visibility = Visibility.Visible;
        }

        private void HideYieldAlertPanel()
        {
            if (bdYieldAlertPanel != null)
            {
                bdYieldAlertPanel.Visibility = Visibility.Collapsed;
            }

            _currentDisplayedYieldAlertLevel = YieldAlertLevel.None;
        }

        private void SetYieldAlertSuppressCheckbox(bool isChecked)
        {
            if (chkYieldAlertSuppress == null)
            {
                return;
            }

            _isUpdatingYieldAlertSuppress = true;
            chkYieldAlertSuppress.IsChecked = isChecked;
            _isUpdatingYieldAlertSuppress = false;
        }

        private void chkYieldAlertSuppress_Checked(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingYieldAlertSuppress)
            {
                return;
            }

            _suppressedYieldAlertLevelForCurrentLot = _currentDisplayedYieldAlertLevel;
            HideYieldAlertPanel();
        }

        private void chkYieldAlertSuppress_Unchecked(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingYieldAlertSuppress)
            {
                return;
            }

            _suppressedYieldAlertLevelForCurrentLot = YieldAlertLevel.None;
            UpdateYieldAll();
        }

        private void UpdateYieldAlertSuppressCheckboxContent(YieldAlertLevel alertLevel)
        {
            if (chkYieldAlertSuppress == null)
            {
                return;
            }

            if (alertLevel == YieldAlertLevel.StopLine)
            {
                chkYieldAlertSuppress.Content = "Tắt báo ngừng line cho lot này";
            }
            else if (alertLevel == YieldAlertLevel.Internal)
            {
                chkYieldAlertSuppress.Content = "Tắt báo nội bộ cho lot này";
            }
            else
            {
                chkYieldAlertSuppress.Content = "Tắt báo tiếp tục theo dõi cho lot này";
            }
        }


        private void txtTriggerYield_PreviewTextInput(object sender, System.Windows.Input.TextCompositionEventArgs e)
        {
            // Chỉ cho phép nhập số, dấu chấm, dấu phẩy
            var tb = sender as TextBox;
            if (tb == null) return; // hoặc xử lý phù hợp

            string current = tb.Text;
            string next = current.Insert(tb.SelectionStart, e.Text);

            // Chấp nhận số thực kiểu 123.45 hoặc 123,45
            e.Handled = !System.Text.RegularExpressions.Regex.IsMatch(next, @"^\d*([.,]?\d*)$");
        }
        private void txtTriggerYield_TextChanged(object sender, TextChangedEventArgs e)
        {
            var tb = sender as TextBox;
            if (tb == null) return; // hoặc xử lý phù hợp
            // Chỉ cho phép duy nhất một dấu '.' hoặc ','
            if (System.Text.RegularExpressions.Regex.IsMatch(tb.Text, @"[^0-9\.,]"))
            {
                int sel = tb.SelectionStart - 1;
                tb.Text = System.Text.RegularExpressions.Regex.Replace(tb.Text, @"[^0-9\.,]", "");
                tb.SelectionStart = Math.Max(sel, 0);
            }
        }
        private void MenuItem_XoaHang_Click1(object sender, RoutedEventArgs e)
        {
           
            //isContextMenuActive=true;// Đánh dấu là đang sử dụng context menu
            _refreshTimer.Stop(); // Dừng timer để tránh cập nhật trong khi xóa
            try
            {
                var selectedItems = dataGrid.SelectedItems.Cast<TestRecord>().ToList();
                if (selectedItems.Count == 0)
                {
                    MessageBox.Show("Bạn chưa chọn dòng để xóa.");
                    return;
                }
                if (MessageBox.Show("Bạn có chắc chắn muốn xóa các dòng đã chọn?", "Xóa dòng", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                {
                    //foreach (var item in selectedItems)
                    //    _records.Remove(item);
                    //SaveToFile();
                    

                    // Lưu lại các lot bị ảnh hưởng
                    var affectedLots = selectedItems.Select(r => r.Lot).Distinct().ToList();

                    // Xóa từng dòng khỏi file lot tương ứng
                    foreach (var item in selectedItems)
                    {
                        //string lotFile = Path.Combine(folderPath, $"{item.Lot}.txt");
                        string lotFile = GetRecordFilePath(item.MaHang, item.Lot);
                        DataFileHelper.DeleteRecordBySTT(item);
                    }

                    foreach (var item in selectedItems)
                        _records.Remove(item);

                    // Lưu lại từng file Lot bị ảnh hưởng
                    
                    UpdateYieldAll(); // update yield tổng
                }
            }
            finally
            {
               _refreshTimer.Start(); // Bật lại timer sau khi xóa
            }
        }

        private void MenuItem_XoaHang_Click(object sender, RoutedEventArgs e)
        {
            _refreshTimer.Stop();
            try
            {
                var selectedItems = dataGrid.SelectedItems.Cast<TestRecord>().ToList();
                if (selectedItems.Count == 0)
                {
                    MessageBox.Show("Bạn chưa chọn dòng để xóa.");
                    return;
                }
                if (MessageBox.Show("Bạn có chắc chắn muốn xóa các dòng đã chọn?", "Xóa dòng", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                {
                    var failedDeletes = new List<TestRecord>();
                    var yieldUpdateRequests = new List<(string lot, DateTime ngayNhap, int startStt)>();
                    foreach (var item in selectedItems)
                    {
                        try
                        {
                            //string lotFile = Path.Combine(folderPath, $"{item.Lot}.txt");
                            string lotFile = GetRecordFilePath(item.MaHang, item.Lot);
                            DataFileHelper.DeleteRecordBySTT(item); // Thử xóa trong file
                                                                    // Lưu lại thông tin để update yield sau khi xóa khỏi _records
                            yieldUpdateRequests.Add((item.Lot, item.NgayNhap, item.STT));
                            _records.Remove(item); // Chỉ xóa trên view nếu xóa file thành công
                        }
                        catch (Exception ex)
                        {
                            failedDeletes.Add(item);
                            File.AppendAllText(logFilePath, $"Lỗi xóa record STT {item.STT} Lot {item.Lot} trong file: {ex.Message}\n {ex.StackTrace}");
                        }
                    }

                    // Cập nhật yield cho các Lot/ngày bị ảnh hưởng (chỉ với record đã xóa thành công)
                    foreach (var req in yieldUpdateRequests)
                    {
                        UpdateYieldFromStt(req.lot, req.ngayNhap, req.startStt);
                    }

                    UpdateYieldAll();
                    // Báo lỗi nếu có dòng không xóa được
                    if (failedDeletes.Count > 0)
                    {
                        string msg = "Không xóa được các dòng sau (có thể file bị khóa hoặc lỗi hệ thống):\n" +
                                     string.Join("\n", failedDeletes.Select(r => $"STT: {r.STT}, Lot: {r.Lot}"));
                        MessageBox.Show(msg, "Lỗi xóa dòng", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }

                   
                }
            }
            finally
            {
                _refreshTimer.Start();
            }
        }

        // Khi thay đổi trường đầu vào Lot, cập nhật lại yield thực tế
        private void txtLot_TextChanged(object sender, TextChangedEventArgs e)
        {
            UpdateYieldAll();
        }
        // Khi vừa bắt đầu edit bất cứ cell nào
        private void dataGrid_BeginningEdit(object sender, DataGridBeginningEditEventArgs e)
        {
            isEditing = true;
        }

        // Khi kết thúc edit một row/cell
        private void dataGrid_RowEditEnding(object sender, DataGridRowEditEndingEventArgs e)
        {
            //SaveToFile();
            isEditing = false;
            
        }
        // Giả sử bạn có DispatcherTimer tên là RefreshTimer


        private void DataGrid_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            isContextMenuActive = true;
        }

        private void DataGrid_ContextMenuClosing(object sender, ContextMenuEventArgs e)
        {
            isContextMenuActive = false;
        }

        private void chkEnableFilter_Checked(object sender, RoutedEventArgs e)
        {
            //cbNguoiTestFilter.Text = txtNguoiTest.Text;
            //dpFromDate.SelectedDate = DateTime.Today;
            //dpToDate.SelectedDate = DateTime.Today;
            isFiltering = true;
            //btnFilter_Click(null, null); // tự động lọc khi bật
            btnFilter_Click(this, new RoutedEventArgs());
        }

        private void chkEnableFilter_Unchecked(object sender, RoutedEventArgs e)
        {
            isFiltering = false;
            dataGrid.ItemsSource = _records; // Hiển thị lại toàn bộ dữ liệu
        }

        private void txtMaHang_TextChanged(object sender, TextChangedEventArgs e)
        {
            var tb = sender as TextBox;

            if (tb == null) return;

            int selectionStart = tb.SelectionStart;

            string upper = tb.Text.ToUpper();

            if (tb.Text != upper)
            {
                tb.Text = upper;
                tb.SelectionStart = selectionStart; // Để con trỏ không nhảy về đầu
            }
            // Lấy giá trị yield nếu có
            string maHang = tb.Text.ToUpper();
            if (MaHangYieldDict.TryGetValue(maHang, out double yield))
            {
                txtTriggerYield.Text = yield.ToString("F2"); // gán vào textbox yield
            }
            else
            {
                txtTriggerYield.Text = ""; // không có thì để rỗng hoặc giá trị mặc định
            }
        }

        private void cbMaHang_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var comboBox = sender as ComboBox;
            if (comboBox == null) return;

            // Nếu ItemsSource là List<string>
            var selectedValue = comboBox.SelectedItem as string;
            if (selectedValue == null) return;

            // Chuyển Text trong ComboBox thành chữ hoa mà không làm nhảy con trỏ
            var tb = comboBox.Template.FindName("PART_EditableTextBox", comboBox) as TextBox;
            if (tb == null) return; // hoặc xử lý phù hợp
            string nonSelected;
            if (tb.SelectionLength > 0)
            {
                string before = tb.Text.Substring(0, tb.SelectionStart);
                string after = tb.Text.Substring(tb.SelectionStart + tb.SelectionLength);
                nonSelected = (before + after).ToUpper();
            }
            else
            {
                nonSelected = tb.Text.ToUpper();
            }

            // Chuyển thành chữ hoa nếu muốn
                string maHang = nonSelected.ToUpper();
                
                // Lấy giá trị yield nếu có
                //string maHang = tb.Text.ToUpper();
                if (MaHangYieldDict.TryGetValue(maHang, out double yield))
                {
                    txtTriggerYield.Text = yield.ToString("F2");
                }
                else
                {
                    txtTriggerYield.Text = "";
                }
            

            // Xử lý logic khi chọn mới ở đây
            //MessageBox.Show("Bạn đã chọn: " + selectedValue);
        }
        private void cbMaHang_LostFocus(object sender, RoutedEventArgs e)
        {
            var comboBox = sender as ComboBox;
            if (comboBox == null || string.IsNullOrWhiteSpace(comboBox.Text))
            {
                return;
            }

            ValidateMaHangInput(showMessage: false);
        }
        private bool ValidateMaHangInput(bool showMessage = true)
        {
            if (cbMaHang == null)
            {
                return true;
            }

            string maHang = (cbMaHang.Text ?? string.Empty).Trim().ToUpperInvariant();
            cbMaHang.Text = maHang;

            if (string.IsNullOrWhiteSpace(maHang))
            {
                txtTriggerYield.Text = "";
                return false;
            }

            var maHangList = ((cbMaHang.ItemsSource as IEnumerable<string>) ?? cbMaHang.Items.Cast<object>().Select(item => item?.ToString() ?? string.Empty))
                .Select(item => (item ?? string.Empty).Trim().ToUpperInvariant())
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .ToList();

            if (maHangList.Count == 0)
            {
                UpdateTriggerYieldByMaHang(maHang, clearWhenMissing: false);
                return true;
            }

            bool isValid = maHangList.Any(item => string.Equals(item, maHang, StringComparison.OrdinalIgnoreCase));
            if (isValid)
            {
                _lastInvalidMaHangAlert = string.Empty;
                _lastInvalidMaHangAlertTime = DateTime.MinValue;
                UpdateTriggerYieldByMaHang(maHang, clearWhenMissing: false);
                return true;
            }

            txtTriggerYield.Text = "";

            if (showMessage)
            {
                ShowInvalidMaHangMessage(maHang);
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    cbMaHang.Focus();
                    if (cbMaHang.Template.FindName("PART_EditableTextBox", cbMaHang) is TextBox editableTextBox)
                    {
                        editableTextBox.SelectAll();
                    }
                }), DispatcherPriority.Input);
            }

            return false;
        }

        private void UpdateTriggerYieldByMaHang(string maHang, bool clearWhenMissing = true)
        {
            string normalizedMaHang = (maHang ?? string.Empty).Trim().ToUpperInvariant();
            if (MaHangYieldDict.TryGetValue(normalizedMaHang, out double yield))
            {
                txtTriggerYield.Text = yield.ToString("F2");
            }
            else if (clearWhenMissing)
            {
                txtTriggerYield.Text = "";
            }
        }

        private void ShowInvalidMaHangMessage(string maHang)
        {
            string normalizedMaHang = (maHang ?? string.Empty).Trim().ToUpperInvariant();
            var now = DateTime.Now;

            if (normalizedMaHang == _lastInvalidMaHangAlert &&
                (now - _lastInvalidMaHangAlertTime).TotalSeconds < 2)
            {
                return;
            }

            _lastInvalidMaHangAlert = normalizedMaHang;
            _lastInvalidMaHangAlertTime = now;

            MessageBox.Show($"Mã hàng '{normalizedMaHang}' không có trong danh sách cbMaHang. Vui lòng kiểm tra lại.", "Sai mã hàng", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        private void txtNguoiTest_TextChanged(object sender, TextChangedEventArgs e)
        {
            var tb = sender as TextBox;
            if (tb == null) return;
            int selectionStart = tb.SelectionStart;
            string upper = tb.Text.ToUpper();
            if (tb.Text != upper)
            {
                tb.Text = upper;
                tb.SelectionStart = selectionStart; // Để con trỏ không nhảy về đầu
            }
        }
        private void btnFilter_Click(object sender, RoutedEventArgs e)
        {
            // Lấy giá trị người test, nếu chưa chọn thì lấy người test hiện tại (ví dụ trong textbox nhập liệu)
            string nguoiTest = cbNguoiTestFilter.Text;
            //string lot = cbLotFilter.Text?.Trim().ToUpper(); // Lấy giá trị Lot từ textbox lọc
            string lot = (cbLotFilter.Text ?? "").Trim().ToUpper();
            //if (string.IsNullOrWhiteSpace(nguoiTest))
            //    nguoiTest = txtNguoiTest.Text;

            // Lấy ngày bắt đầu và kết thúc, nếu null thì mặc định là ngày hiện tại
            DateTime fromDate = dpFromDate.SelectedDate ?? DateTime.Today;
            DateTime toDate = dpToDate.SelectedDate ?? DateTime.Today;

            // Đảm bảo toDate >= fromDate
            if (toDate < fromDate)
            {
                var tmp = fromDate;
                fromDate = toDate;
                toDate = tmp;
            }

            // Lọc dữ liệu
            //var filtered = _records.Where(r =>
            //    (string.IsNullOrWhiteSpace(nguoiTest) || r.NguoiTest.Equals(nguoiTest, StringComparison.OrdinalIgnoreCase)) &&
            //    (r.NgayNhap.Date >= fromDate.Date && r.NgayNhap.Date <= toDate.Date)
            //).ToList();
            var filtered = _records.Where(r =>
    (string.IsNullOrWhiteSpace(nguoiTest) || r.NguoiTest.Equals(nguoiTest, StringComparison.OrdinalIgnoreCase)) &&
    (string.IsNullOrWhiteSpace(lot) || r.Lot.Equals(lot, StringComparison.OrdinalIgnoreCase)) &&
    (r.NgayNhap.Date >= fromDate.Date && r.NgayNhap.Date <= toDate.Date)
).ToList();

            // Hiển thị lên DataGrid
            dataGrid.ItemsSource = filtered;
            if (chkEnableFilter.IsChecked == false)
            {
                chkEnableFilter.IsChecked= true; // Tự động bật filter nếu chưa bật
            }
            
        }

        public List<MaHangSummary> GetMaHangSummary(string nguoiTest, DateTime ngay)
        {
            return _records
                .Where(r => r.NguoiTest == nguoiTest && r.NgayNhap.Date == ngay.Date)
                .GroupBy(r => r.MaHang)
                .Select(g => new MaHangSummary
                {
                    MaHang = g.Key,
                    TongPass = g.Sum(x => x.TestPass),
                    TongFail = g.Sum(x => x.TestFail)
                })
                .ToList();
        }
        private void spSanLuongTheoNgay_MouseEnter(object sender, MouseEventArgs e)
        {
            // Lấy giá trị người test, nếu chưa chọn thì lấy người test hiện tại (ví dụ trong textbox nhập liệu)
            string nguoiTest = txtNguoiTest.Text;
            //if (string.IsNullOrWhiteSpace(nguoiTest))
            //    nguoiTest = txtNguoiTest.Text;

            // Lấy ngày bắt đầu và kết thúc, nếu null thì mặc định là ngày hiện tại
            DateTime fromDate = dpFromDate.SelectedDate ?? DateTime.Today;
            //DateTime toDate = dpToDate.SelectedDate ?? DateTime.Today;
            var detailList = GetMaHangSummaryTrongNgay(txtNguoiTest.Text, fromDate);
            if (detailList.Count == 0)
            {             
                return;
            }
            icSanLuongDetail.ItemsSource = detailList;
            popupSanLuong.IsOpen = true;
        }
        private void spSanLuongTheoNgay_MouseLeave(object sender, MouseEventArgs e)
        {
            popupSanLuong.IsOpen = false;
        }
        public List<MaHangSummary> GetMaHangSummaryTrongNgay(DateTime ngay)
        {
            // Giả sử _records là ObservableCollection<TestRecord> đã có sẵn trong class
            return _records
                .Where(r => r.NgayNhap.Date == ngay.Date)
                .GroupBy(r => r.MaHang)
                .Select(g => new MaHangSummary
                {
                    MaHang = g.Key,
                    TongPass = g.Sum(x => x.TestPass),
                    TongFail = g.Sum(x => x.TestFail)
                })
                .ToList();
        }

        public List<MaHangSummary> GetMaHangSummaryTrongNgay(string nguoiTest, DateTime ngay)
        {
                    return _records
                .Where(r => r.NguoiTest == nguoiTest && r.NgayNhap.Date == ngay.Date)
                .GroupBy(r => new { r.MaHang, r.Lot })
                .Select(g => new MaHangSummary
                {
                    MaHang = g.Key.MaHang,
                    Lot = g.Key.Lot,
                    TongPass = g.Sum(x => x.TestPass),
                    TongFail = g.Sum(x => x.TestFail)
                })
                .ToList();
        }

        private void TextBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            ((TextBox)sender).SelectAll();
        }

        private string GetRecordFilePath(string maHang, string lot)
        {
            string safeMaHang = SanitizeFilePart((maHang ?? "").Trim().ToUpper());
            string safeLot = SanitizeFilePart((lot ?? "").Trim());
            return Path.Combine(folderPath, $"{safeMaHang}_{safeLot}.txt");
        }

        private string SanitizeFilePart(string value)
        {
            foreach (char c in Path.GetInvalidFileNameChars())
            {
                value = value.Replace(c, '_');
            }
            return value;
        }

        private bool _syncingQc = false;

        private void txtTestPass_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_syncingQc) return;
            if (txtSLQcKiem == null) return;

            // Chỉ sync khi nhập được số nguyên
            if (int.TryParse(txtTestPass.Text.Trim(), out int pass))
            {
                _syncingQc = true;
                txtSLQcKiem.Text = pass.ToString();
                _syncingQc = false;
            }
        }
    }
}
