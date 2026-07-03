using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CD1
{
    public partial class Form1 : Form
    {
        string folder = "";
        bool enableDebug = false;

        readonly object statsLock = new object();
        Dictionary<int, int> totalInputStats = new Dictionary<int, int>();
        Dictionary<int, int> totalOutputStats = new Dictionary<int, int>();

        DateTime startTime;
        System.Windows.Forms.Timer uiTimer;
        CancellationTokenSource cts;
        enum PassMode
        {
            Unknown,
            Expand,
            Collapse
        }
        ProgressBar progressBar;
        Label lblName;
        Label lblTime;
        Label lblAlgo;
        Label lblPercent;
        Label lblPath;
        Label lblProgress;
        DataGridView gridStats;
        TabControl tabControl;
        CheckBox chkStats;
        CheckBox chkNoOut;
        CheckBox chkDebug;
        TextBox txtDebug;
        Button btnSelect;
        Button btnStart;
        Button btnCancel;
        enum ProduceWay
        {
            None,
            Expand,   // число target было получено/использовано как target -> единицы
            Collapse  // число target было получено как единицы -> target
        }
        public Form1()
        {
            InitializeComponent();
            BuildUI();
            CheckTrial();
        }

        class Node
        {
            public int Value;
            public NodeKind Kind;
            public int SourceTarget;

            public Node(int value, NodeKind kind, int sourceTarget = 0)
            {
                Value = value;
                Kind = kind;
                SourceTarget = sourceTarget;
            }
        }

        enum NodeKind
        {
            OriginalSingle,
            OriginalGroup,
            ExpandedUnit,
            CollapsedNumber
        }

        void CheckTrial()
        {
            try
            {
                DateTime currentUtc = GetNetworkTimeUtcSafe();

                if (currentUtc > new DateTime(2026, 5, 8, 0, 0, 0, DateTimeKind.Utc))
                {
                    MessageBox.Show("Триал закончился");
                    Environment.Exit(0);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Ошибка при подключении к интернету для проверки даты: " + ex.Message);
                Environment.Exit(0);
            }
        }
        DateTime GetNetworkTimeFromServer(string ntpServer)
        {
            byte[] ntpData = new byte[48];
            ntpData[0] = 0x1B;

            IPAddress[] addresses = Dns.GetHostAddresses(ntpServer);

            var ipv4 = addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
            if (ipv4 == null)
                throw new Exception("Нет IPv4-адреса для " + ntpServer);

            var ipEndPoint = new IPEndPoint(ipv4, 123);

            using (var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
            {
                socket.ReceiveTimeout = 3000;
                socket.SendTimeout = 3000;

                socket.Connect(ipEndPoint);
                socket.Send(ntpData);

                int received = socket.Receive(ntpData);
                if (received < 48)
                    throw new Exception("Некорректный ответ от " + ntpServer);
            }

            const byte serverReplyTime = 40;

            ulong intPart = ((ulong)ntpData[serverReplyTime] << 24) |
                            ((ulong)ntpData[serverReplyTime + 1] << 16) |
                            ((ulong)ntpData[serverReplyTime + 2] << 8) |
                            ntpData[serverReplyTime + 3];

            ulong fractPart = ((ulong)ntpData[serverReplyTime + 4] << 24) |
                              ((ulong)ntpData[serverReplyTime + 5] << 16) |
                              ((ulong)ntpData[serverReplyTime + 6] << 8) |
                              ntpData[serverReplyTime + 7];

            ulong milliseconds = (intPart * 1000) + ((fractPart * 1000) / 0x100000000L);

            DateTime ntpEpoch = new DateTime(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            return ntpEpoch.AddMilliseconds((long)milliseconds);
        }
        DateTime GetNetworkTimeUtcSafe()
        {
            string[] servers =
            {
        "pool.ntp.org",
        "time.google.com",
        "time.windows.com",
        "time.cloudflare.com"
    };

            foreach (var server in servers)
            {
                try
                {
                    var time = GetNetworkTimeFromServer(server);
                    return time;
                }
                catch
                {
                    // пробуем следующий сервер
                }
            }

            throw new Exception("Не удалось получить время ни с одного NTP-сервера.");
        }
        void BuildUI()
        {
            Text = "CD Программа";
            Width = 900;
            Height = 600;
            StartPosition = FormStartPosition.CenterScreen;

            tabControl = new TabControl { Dock = DockStyle.Fill };
            var tabProcess = new TabPage("Обработка");
            var tabStats = new TabPage("Статистика");

            lblName = new Label
            {
                Text = "CD Замена",
                Left = 20,
                Top = 10,
                Width = 160,
                Font = new Font(Font.FontFamily, 10, FontStyle.Bold)
            };

            btnSelect = new Button
            {
                Text = "Папка CD-in",
                Left = 20,
                Top = 60,
                Width = 140,
                Height = 40
            };
            btnSelect.Click += BtnSelect_Click;

            lblPath = new Label
            {
                Left = 200,
                Top = 60,
                Width = 620,
                Height = 40,
                BorderStyle = BorderStyle.FixedSingle,
                Text = "",
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font(Font.FontFamily, 9),
                AutoEllipsis = true
            };

            chkStats = new CheckBox
            {
                Text = "Статистика",
                Left = 620,
                Top = 155,
                Width = 120
            };

            chkNoOut = new CheckBox
            {
                Text = "Без папки CD-out",
                Left = 620,
                Top = 185,
                Width = 160
            };

            chkDebug = new CheckBox
            {
                Text = "Дебаг",
                Left = 620,
                Top = 215,
                Width = 120,
                Checked = enableDebug
            };
            chkDebug.CheckedChanged += (s, e) =>
            {
                enableDebug = chkDebug.Checked;
                txtDebug.Visible = enableDebug;
            };

            txtDebug = new TextBox
            {
                Left = 20,
                Top = 150,
                Width = 580,
                Height = 200,
                Multiline = true,
                ScrollBars = ScrollBars.Both,
                ReadOnly = true,
                WordWrap = false,
                Visible = enableDebug
            };

            var topPanel = new Panel
            {
                Left = 20,
                Top = 360,
                Width = 800,
                Height = 40,
            };

            lblTime = new Label
            {
                Left = 00,
                Top = 10,
                Width = 250,
                Text = "00.00.00 мин/сек/мсек"
            };

            lblAlgo = new Label
            {
                Left = 360,
                Top = 10,
                Width = 250,
                Text = "Алгоритм"
            };

            lblPercent = new Label
            {
                Left = 650,
                Top = 10,
                Width = 100,
                Text = "0 %"
            };

            topPanel.Controls.Add(lblTime);
            topPanel.Controls.Add(lblAlgo);
            topPanel.Controls.Add(lblPercent);

            progressBar = new ProgressBar
            {
                Left = 20,
                Top = 400,
                Width = 800,
                Height = 25
            };

            lblProgress = new Label
            {
                Left = 20,
                Top = 430,
                Width = 800,
            };

            btnCancel = new Button
            {
                Text = "Отменить",
                Left = 20,
                Top = 460,
                Width = 390,
                Height = 40,
                Enabled = false
            };
            btnCancel.Click += BtnCancel_Click;

            btnStart = new Button
            {
                Text = "Выполнить",
                Left = 430,
                Top = 460,
                Width = 390,
                Height = 40
            };
            btnStart.Click += BtnStart_Click;

            uiTimer = new System.Windows.Forms.Timer();
            uiTimer.Interval = 50;
            uiTimer.Tick += UiTimer_Tick;

            tabProcess.Controls.Add(lblName);
            tabProcess.Controls.Add(btnSelect);
            tabProcess.Controls.Add(lblPath);
            tabProcess.Controls.Add(chkStats);
            tabProcess.Controls.Add(chkNoOut);
            tabProcess.Controls.Add(chkDebug);
            tabProcess.Controls.Add(txtDebug);
            tabProcess.Controls.Add(topPanel);
            tabProcess.Controls.Add(progressBar);
            tabProcess.Controls.Add(lblProgress);
            tabProcess.Controls.Add(btnCancel);
            tabProcess.Controls.Add(btnStart);

            gridStats = new DataGridView
            {
                Dock = DockStyle.Fill,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                AllowUserToAddRows = false,
                ReadOnly = true,
                RowHeadersVisible = false
            };

            gridStats.Columns.Add("Number", "Число");
            gridStats.Columns.Add("Input", "Вход");
            gridStats.Columns.Add("Output", "Выход");
            gridStats.Columns.Add("Diff", "Разница");

            tabStats.Controls.Add(gridStats);
            tabControl.TabPages.Add(tabProcess);
            tabControl.TabPages.Add(tabStats);
            Controls.Add(tabControl);
        }

        void UiTimer_Tick(object sender, EventArgs e)
        {
            var elapsed = DateTime.Now - startTime;
            lblTime.Text = string.Format("{0:00}.{1:00}.{2:000} мин/сек/мсек",
                elapsed.Minutes,
                elapsed.Seconds,
                elapsed.Milliseconds);
        }

        void SetRunningState(bool isRunning)
        {
            if (InvokeRequired)
            {
                Invoke((Action)(() => SetRunningState(isRunning)));
                return;
            }

            btnStart.Enabled = !isRunning;
            btnSelect.Enabled = !isRunning;
            btnCancel.Enabled = isRunning;
        }

        void LogDebug(string text)
        {
            if (!enableDebug) return;

            if (txtDebug.InvokeRequired)
            {
                txtDebug.Invoke((Action)(() => txtDebug.AppendText(text + Environment.NewLine)));
            }
            else
            {
                txtDebug.AppendText(text + Environment.NewLine);
            }
        }

        void ClearDebug()
        {
            if (!enableDebug) return;

            if (txtDebug.InvokeRequired)
                txtDebug.Invoke((Action)(() => txtDebug.Clear()));
            else
                txtDebug.Clear();
        }

        private void BtnSelect_Click(object sender, EventArgs e)
        {
            var d = new FolderBrowserDialog();
            if (d.ShowDialog() == DialogResult.OK)
            {
                folder = d.SelectedPath;
                lblPath.Text = folder;
            }
        }

        private void BtnCancel_Click(object sender, EventArgs e)
        {
            if (cts != null && !cts.IsCancellationRequested)
            {
                cts.Cancel();
                lblProgress.Text = "Отмена запрошена...";
            }
        }

        private async void BtnStart_Click(object sender, EventArgs e)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            {
                MessageBox.Show("Выберите папку с файлами");
                return;
            }

            ClearDebug();

            if (chkStats.Checked)
            {
                gridStats.Rows.Clear();
                ResetTotalStats();
            }

            var files = Directory.GetFiles(folder, "*.txt");
            if (files.Length == 0)
            {
                MessageBox.Show("В выбранной папке нет txt-файлов");
                return;
            }

            cts?.Dispose();
            cts = new CancellationTokenSource();
            var token = cts.Token;

            progressBar.Value = 0;
            progressBar.Maximum = files.Length;
            lblPercent.Text = "0 %";
            lblAlgo.Text = "Encode";
            lblProgress.Text = "Выполнение...";
            startTime = DateTime.Now;
            uiTimer.Start();
            SetRunningState(true);

            try
            {
                if (files.Length == 1)
                {
                    await Task.Run(() => ProcessFile(files[0], token), token);
                }
                else
                {
                    for (int i = 0; i < files.Length; i += 2)
                    {
                        token.ThrowIfCancellationRequested();

                        var batch = files.Skip(i).Take(2)
                            .Select(f => Task.Run(() => ProcessFile(f, token), token))
                            .ToArray();

                        await Task.WhenAll(batch);
                    }
                }

                if (token.IsCancellationRequested)
                {
                    lblProgress.Text = "Операция отменена";
                    return;
                }

                if (chkStats.Checked)
                {
                    ShowTotalStats();
                    tabControl.SelectedIndex = 1;
                    lblProgress.Text = "Расчёт выполнен! (см. вкладку Статистика)";
                }
                else
                {
                    lblProgress.Text = "Расчёт выполнен!";
                }
            }
            catch (OperationCanceledException)
            {
                lblProgress.Text = "Операция отменена";
            }
            catch (Exception ex)
            {
                MessageBox.Show("Ошибка запуска: " + ex.Message);
                lblProgress.Text = "Ошибка выполнения";
            }
            finally
            {
                uiTimer.Stop();
                SetRunningState(false);
                cts?.Dispose();
                cts = null;
            }
        }

        private List<Node> BuildNodes(List<int> data)
        {
            var result = new List<Node>();
            int i = 0;

            while (i < data.Count)
            {
                int val = data[i];
                int count = 1;

                while (i + count < data.Count && data[i + count] == val)
                    count++;

                if (count == 1)
                {
                    result.Add(new Node(val, NodeKind.OriginalSingle));
                }
                else
                {
                    for (int k = 0; k < count; k++)
                        result.Add(new Node(val, NodeKind.OriginalGroup));
                }

                i += count;
            }

            return result;
        }

        private string NodesToDebugString(List<Node> data)
        {
            return string.Join(" ", data.Select(n =>
            {
                string suffix = n.Kind switch
                {
                    NodeKind.OriginalSingle => "S",
                    NodeKind.OriginalGroup => "G",
                    NodeKind.ExpandedUnit => "E",
                    NodeKind.CollapsedNumber => "C",
                    _ => "?"
                };

                if (n.SourceTarget > 0)
                    return $"{n.Value}{suffix}[{n.SourceTarget}]";

                return $"{n.Value}{suffix}";
            }));
        }
        private List<int> ProtectOriginalSingles(List<Node> data)
        {
            var result = new List<int>();

            foreach (var n in data)
            {
                if (n.Kind == NodeKind.OriginalSingle && n.Value >= 3)
                {
                    result.Add(2);
                    result.Add(n.Value);
                    result.Add(2);
                }
                else
                {
                    result.Add(n.Value);
                }
            }

            return result;
        }
        private List<int> ProcessNodes(
    List<int> numbers,
    string fileName,
    string debugFolder,
    CancellationToken token)
        {
            var data = BuildNodes(numbers);

            // ГЛОБАЛЬНЫЕ ОГРАНИЧЕНИЯ
            var produceWays = new Dictionary<int, ProduceWay>();
            var originalNumbers = new HashSet<int>(numbers);

            LogDebug("========================================");
            LogDebug("Файл: " + fileName);
            LogDebug("START (" + data.Count + "): " + NodesToDebugString(data));
            LogDebug("VALS: " + string.Join(" ", data.Select(x => x.Value)));

            var passTargets = BuildStats(numbers)
                .Keys
                .Where(k => k >= 2)
                .OrderByDescending(k => k)
                .ToList();

            foreach (int target in passTargets)
            {
                if (token.IsCancellationRequested)
                {
                    LogDebug("CANCELLED in ProcessNodes");
                    return numbers;
                }

                if (target == 2)
                {
                    data = ApplyLayerTwo(data, token, produceWays, originalNumbers);
                }
                else
                {
                    data = ApplyLayerNodesDeterministic(
                        data,
                        target,
                        token,
                        produceWays,
                        originalNumbers);
                }

                SaveDebugPass(debugFolder, target, data);

                LogDebug($"PASS {target} ({data.Count}): " + NodesToDebugString(data));
                LogDebug($"VALS {target}: " + string.Join(" ", data.Select(x => x.Value)));
            }

            LogDebug("FINAL (" + data.Count + "): " + NodesToDebugString(data));
            LogDebug("FINAL VALS: " + string.Join(" ", data.Select(x => x.Value)));
            LogDebug("========================================");

            var result = ProtectOriginalSingles(data);
            result.Insert(0, result.Count);
            return result;
        }
        private void SavePassNumbers(string debugFolder, int passIndex, IEnumerable<int> values)
        {
            if (!enableDebug || string.IsNullOrWhiteSpace(debugFolder))
                return;

            Directory.CreateDirectory(debugFolder);
            string passPath = Path.Combine(debugFolder, passIndex + ".txt");
            File.WriteAllLines(passPath, values.Select(v => v.ToString()));
        }

        private string PrepareDebugFolder(string outputFolder, string baseName, int blockIndex)
        {
            if (!enableDebug)
                return null;

            string rootDebugFolder = Path.Combine(outputFolder, baseName + "-debug");
            string blockDebugFolder = Path.Combine(rootDebugFolder, blockIndex.ToString());
            Directory.CreateDirectory(blockDebugFolder);
            return blockDebugFolder;
        }

        private List<Node> ApplyLayerNodesDeterministic(
     List<Node> data,
     int target,
     CancellationToken token,
     Dictionary<int, ProduceWay> produceWays,
     HashSet<int> originalNumbers)
        {
            var result = new List<Node>();
            int i = 0;
            int onesLen = target - 1;
            PassMode mode = PassMode.Unknown;

            produceWays.TryGetValue(target, out ProduceWay fixedWay);

            LogDebug($"TARGET {target}: START MODE = {mode}, FIXED WAY = {fixedWay}");

            while (i < data.Count)
            {
                if (token.IsCancellationRequested)
                {
                    LogDebug($"TARGET {target}: CANCELLED");
                    return data;
                }

                bool canExpand =
                    fixedWay != ProduceWay.Collapse &&
                    CanExpandSingleVisible(data, i, target);

                bool canCollapse =
                    fixedWay != ProduceWay.Expand &&
                    CanCollapseRunVisible(data, i, target);

                if (mode == PassMode.Unknown)
                {
                    if (canExpand)
                    {
                        mode = PassMode.Expand;
                        LogDebug($"TARGET {target}: MODE -> EXPAND at index {i}");
                    }
                    else if (canCollapse)
                    {
                        mode = PassMode.Collapse;
                        LogDebug($"TARGET {target}: MODE -> COLLAPSE at index {i}");
                    }
                }

                if (mode == PassMode.Expand && canExpand)
                {
                    produceWays[target] = ProduceWay.Expand;
                    fixedWay = ProduceWay.Expand;

                    for (int k = 0; k < onesLen; k++)
                        result.Add(new Node(1, NodeKind.ExpandedUnit, target));

                    LogDebug($"TARGET {target}: EXPAND at index {i} => {onesLen} ones");
                    i++;
                    continue;
                }

                if (mode == PassMode.Collapse && canCollapse)
                {
                    produceWays[target] = ProduceWay.Collapse;
                    fixedWay = ProduceWay.Collapse;

                    result.Add(new Node(target, NodeKind.CollapsedNumber, target));

                    LogDebug($"TARGET {target}: COLLAPSE at index {i} => value {target}");
                    i += onesLen;
                    continue;
                }

                result.Add(new Node(data[i].Value, data[i].Kind, data[i].SourceTarget));
                i++;
            }

            LogDebug($"TARGET {target}: FINAL MODE = {mode}, FIXED WAY = {fixedWay}");
            return result;
        }
       
        void ProcessFile(string path, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();

            try
            {
                string outputFolder;

                if (chkNoOut.Checked)
                {
                    outputFolder = folder;
                }
                else
                {
                    var parentDir = Directory.GetParent(folder);

                    if (parentDir == null)
                        throw new Exception("Не удалось определить родительскую папку.");

                    outputFolder = Path.Combine(parentDir.FullName, "CD-out");

                    if (!Directory.Exists(outputFolder))
                        Directory.CreateDirectory(outputFolder);
                }

                string baseName = Path.GetFileNameWithoutExtension(path);
                string outTxtPath = Path.Combine(outputFolder, baseName + "-CDout.txt");
                string outBinPath = Path.Combine(outputFolder, baseName + "-CDout.bin");

                using (var inFs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = new StreamReader(inFs))
                using (var outTxtFs = new FileStream(outTxtPath, FileMode.Create, FileAccess.Write, FileShare.Read))
                using (var writer = new StreamWriter(outTxtFs))
                using (var outBinFs = new FileStream(outBinPath, FileMode.Create, FileAccess.Write, FileShare.Read))
                {
                    int blockIndex = 0;

                    while (true)
                    {
                        token.ThrowIfCancellationRequested();

                        var block = ReadNextBlock(reader);
                        if (block == null)
                            break;

                        blockIndex++;

                        LogDebug($"--- BLOCK {blockIndex} START ---");
                        LogDebug("IN : " + string.Join(" ", block));

                        string debugFolder = PrepareDebugFolder(outputFolder, baseName, blockIndex);
                        var processed = ProcessNodes(block, $"{Path.GetFileName(path)} / block {blockIndex}", debugFolder, token);

                        LogDebug("OUT: " + string.Join(" ", processed));
                        LogDebug($"--- BLOCK {blockIndex} END ---");

                        WriteTextBlock(writer, processed);
                        WriteBinaryBlock(outBinFs, processed);

                        if (chkStats.Checked)
                            AccumulateStats(block, processed);
                    }
                }

                UpdateProgress();
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested)
                {
                    Invoke((Action)(() =>
                        MessageBox.Show($"Ошибка {Path.GetFileName(path)}: {ex.Message}")));
                }
            }
        }

        Dictionary<int, int> BuildStats(List<int> data)
        {
            var stats = new Dictionary<int, int>();

            foreach (var num in data)
            {
                if (num == 1) continue;

                if (!stats.ContainsKey(num))
                    stats[num] = 0;

                stats[num] += num;
            }

            int i = 0;
            while (i < data.Count)
            {
                if (data[i] != 1)
                {
                    i++;
                    continue;
                }

                int count = 1;
                while (i + count < data.Count && data[i + count] == 1)
                    count++;

                int target = count + 1;

                if (!stats.ContainsKey(target))
                    stats[target] = 0;

                stats[target] += count;
                i += count;
            }

            return stats;
        }

        void UpdateProgress()
        {
            Invoke((Action)(() =>
            {
                progressBar.Value = Math.Min(progressBar.Value + 1, progressBar.Maximum);

                int percent = progressBar.Maximum > 0
                    ? (int)((double)progressBar.Value / progressBar.Maximum * 100)
                    : 0;

                lblPercent.Text = percent + " %";
                lblProgress.Text = $"Обработано файлов: {progressBar.Value} из {progressBar.Maximum}";
            }));
        }

        private string EncodeNumberToBinary(int value)
        {
            if (value < 1)
                throw new ArgumentException("Число для бинарного кодирования должно быть >= 1");

            return new string('1', value - 1) + "0";
        }

        private string Encode24BitInt(int value)
        {
            if (value < 0 || value > 0xFFFFFF)
                throw new ArgumentOutOfRangeException(nameof(value), "Значение должно помещаться в 24 бита");

            return Convert.ToString(value, 2).PadLeft(24, '0');
        }

        private string BuildBinaryBlock(List<int> processed)
        {
            var data = processed.Skip(1).ToList();
            string header = Encode24BitInt(data.Count);
            string payload = string.Concat(data.Select(EncodeNumberToBinary));
            return header + payload;
        }

        private byte[] BitStringToBytes(string bits)
        {
            int paddedLength = ((bits.Length + 7) / 8) * 8;
            bits = bits.PadRight(paddedLength, '0');

            byte[] bytes = new byte[paddedLength / 8];

            for (int i = 0; i < bytes.Length; i++)
            {
                string byteString = bits.Substring(i * 8, 8);
                bytes[i] = Convert.ToByte(byteString, 2);
            }

            return bytes;
        }

        private void WriteBinaryOutput(string binPath, List<int> processed)
        {
            string bits = BuildBinaryBlock(processed);
            byte[] bytes = BitStringToBytes(bits);

            using (var fs = new FileStream(binPath, FileMode.Create, FileAccess.Write, FileShare.Read))
            {
                fs.Write(bytes, 0, bytes.Length);
            }
        }


        void ResetTotalStats()
        {
            lock (statsLock)
            {
                totalInputStats = new Dictionary<int, int>();
                totalOutputStats = new Dictionary<int, int>();
            }
        }

        void MergeStats(Dictionary<int, int> target, Dictionary<int, int> source)
        {
            foreach (var pair in source)
            {
                if (!target.ContainsKey(pair.Key))
                    target[pair.Key] = 0;

                target[pair.Key] += pair.Value;
            }
        }

        void AccumulateStats(List<int> input, List<int> output)
        {
            var inputStats = BuildStats(input);
            var outputStats = BuildStats(output.Skip(1).ToList());

            lock (statsLock)
            {
                MergeStats(totalInputStats, inputStats);
                MergeStats(totalOutputStats, outputStats);
            }
        }

        void ShowTotalStats()
        {
            if (InvokeRequired)
            {
                Invoke((Action)ShowTotalStats);
                return;
            }

            gridStats.Rows.Clear();

            Dictionary<int, int> inputCopy;
            Dictionary<int, int> outputCopy;

            lock (statsLock)
            {
                inputCopy = new Dictionary<int, int>(totalInputStats);
                outputCopy = new Dictionary<int, int>(totalOutputStats);
            }

            var allKeys = inputCopy.Keys
                .Union(outputCopy.Keys)
                .Where(k => k != 1)
                .OrderByDescending(k => k);

            foreach (var key in allKeys)
            {
                int inSum = inputCopy.GetValueOrDefault(key, 0);
                int outSum = outputCopy.GetValueOrDefault(key, 0);
                gridStats.Rows.Add(key, inSum, outSum, inSum - outSum);
            }

            int totalIn = inputCopy.Values.Sum();
            int totalOut = outputCopy.Values.Sum();

            gridStats.Rows.Add("Всего", totalIn, totalOut, totalIn - totalOut);

            double percentOut = totalIn == 0 ? 0 : (double)totalOut / totalIn * 100.0;
            double percentDiff = 100.0 - percentOut;

            gridStats.Rows.Add("%", "100", percentOut.ToString("F2"), percentDiff.ToString("F2"));
        }

        private bool IsVisibleOne(Node node)
        {
            return node.Value == 1;
        }

        private bool IsVisibleTarget(Node node, int target)
        {
            return node.Value == target;
        }
        private bool CanExpandSingleVisible(List<Node> data, int index, int target)
        {
            if (target == 2)
                return false;

            if (index < 0 || index >= data.Count)
                return false;

            var node = data[index];

            if (!(node.Value == target && node.Kind == NodeKind.OriginalSingle))
                return false;

            bool leftIsOne =
                index > 0 &&
                IsVisibleOne(data[index - 1]);

            bool rightIsOne =
                index < data.Count - 1 &&
                IsVisibleOne(data[index + 1]);

            return !leftIsOne && !rightIsOne;
        }
        private bool CanCollapseRunVisible(List<Node> data, int index, int target)
        {
            int onesLen = target - 1;

            if (onesLen <= 0)
                return false;

            if (index < 0 || index + onesLen > data.Count)
                return false;

            for (int k = 0; k < onesLen; k++)
            {
                if (!IsVisibleOne(data[index + k]))
                    return false;
            }

            bool leftIsOne =
                index > 0 &&
                IsVisibleOne(data[index - 1]);

            bool rightIsOne =
                index + onesLen < data.Count &&
                IsVisibleOne(data[index + onesLen]);

            if (leftIsOne || rightIsOne)
                return false;

            bool leftIsTarget =
                index > 0 &&
                IsVisibleTarget(data[index - 1], target);

            bool rightIsTarget =
                index + onesLen < data.Count &&
                IsVisibleTarget(data[index + onesLen], target);

            if (leftIsTarget || rightIsTarget)
                return false;

            return true;
        }
        private List<Node> ApplyLayerTwo(
     List<Node> data,
     CancellationToken token,
     Dictionary<int, ProduceWay> produceWays,
     HashSet<int> originalNumbers)
        {
            var result = new List<Node>();
            int i = 0;

            LogDebug("TARGET 2: SPECIAL PASS START");

            while (i < data.Count)
            {
                if (token.IsCancellationRequested)
                {
                    LogDebug("TARGET 2: CANCELLED");
                    return data;
                }

                var current = data[i];

                bool leftIsOne = i > 0 && data[i - 1].Value == 1;
                bool rightIsOne = i < data.Count - 1 && data[i + 1].Value == 1;

                bool leftIsTwo = i > 0 && data[i - 1].Value == 2;
                bool rightIsTwo = i < data.Count - 1 && data[i + 1].Value == 2;

                bool canExpandTwo =
                    current.Value == 2 &&
                    current.Kind == NodeKind.OriginalSingle &&
                    !leftIsOne &&
                    !rightIsOne;

                bool canCollapseOne =
                    current.Value == 1 &&
                    !leftIsOne &&
                    !rightIsOne &&
                    !leftIsTwo &&
                    !rightIsTwo;

                if (canExpandTwo)
                {
                    result.Add(new Node(1, NodeKind.ExpandedUnit, 2));
                    LogDebug($"TARGET 2: EXPAND at index {i} => 1");
                    i++;
                    continue;
                }

                if (canCollapseOne)
                {
                    result.Add(new Node(2, NodeKind.CollapsedNumber, 2));
                    LogDebug($"TARGET 2: COLLAPSE at index {i} => 2");
                    i++;
                    continue;
                }

                result.Add(new Node(current.Value, current.Kind, current.SourceTarget));
                i++;
            }

            if (!CanReverseLayerTwoRestore(data, result))
            {
                LogDebug("TARGET 2: REVERSE CHECK FAILED, PASS SKIPPED");
                return data;
            }

            LogDebug("TARGET 2: SPECIAL PASS END");
            return result;
        }
        private bool CanReverseLayerTwoRestore(List<Node> original, List<Node> encoded)
        {
            var restored = ReverseLayerTwoCheck(encoded);

            if (restored.Count != original.Count)
                return false;

            for (int i = 0; i < original.Count; i++)
            {
                if (restored[i].Value != original[i].Value)
                    return false;
            }

            return true;
        }
        private List<Node> ReverseLayerTwoCheck(List<Node> data)
        {
            var result = new List<Node>();
            int i = 0;

            while (i < data.Count)
            {
                var current = data[i];

                bool leftIsOne = i > 0 && data[i - 1].Value == 1;
                bool rightIsOne = i < data.Count - 1 && data[i + 1].Value == 1;

                bool leftIsTwo = i > 0 && data[i - 1].Value == 2;
                bool rightIsTwo = i < data.Count - 1 && data[i + 1].Value == 2;

                bool canRestoreOne =
                    current.Value == 2 &&
                    !leftIsOne &&
                    !rightIsOne &&
                    !leftIsTwo &&
                    !rightIsTwo;

                bool canRestoreTwo =
                    current.Value == 1 &&
                    !leftIsOne &&
                    !rightIsOne &&
                    !leftIsTwo &&
                    !rightIsTwo;

                if (canRestoreOne)
                {
                    result.Add(new Node(1, NodeKind.OriginalSingle));
                    i++;
                    continue;
                }

                if (canRestoreTwo)
                {
                    result.Add(new Node(2, NodeKind.OriginalSingle));
                    i++;
                    continue;
                }

                result.Add(new Node(current.Value, current.Kind, current.SourceTarget));
                i++;
            }

            return result;
        }
        private List<int> ReadNextBlock(StreamReader reader)
        {
            string line;

            do
            {
                line = reader.ReadLine();
                if (line == null)
                    return null;
            }
            while (string.IsNullOrWhiteSpace(line));

            if (!int.TryParse(line.Trim(), out int blockLength))
                throw new Exception("Некорректная длина блока: " + line);

            var block = new List<int>(blockLength);

            for (int i = 0; i < blockLength; i++)
            {
                string valueLine = reader.ReadLine();
                if (valueLine == null)
                    throw new Exception("Файл оборвался внутри блока.");

                if (!int.TryParse(valueLine.Trim(), out int value))
                    throw new Exception("Некорректное число в блоке: " + valueLine);

                block.Add(value);
            }

            return block;
        }
        private void WriteTextBlock(StreamWriter writer, List<int> processed)
        {
            foreach (var num in processed)
                writer.WriteLine(num);
        }
        private void WriteBinaryBlock(Stream stream, List<int> processed)
        {
            string bits = BuildBinaryBlock(processed);
            byte[] bytes = BitStringToBytes(bits);
            stream.Write(bytes, 0, bytes.Length);
        }
        void SaveDebugPass(string folderPath, int passIndex, List<Node> data)
        {
            if (!enableDebug) return;

            if (!Directory.Exists(folderPath))
                Directory.CreateDirectory(folderPath);

            string filePath = Path.Combine(folderPath, passIndex + ".txt");

            using (var writer = new StreamWriter(filePath))
            {
                writer.WriteLine(data.Count); // длина

                foreach (var n in data)
                    writer.WriteLine(n.Value); // только числа
            }
        }
    }

}
