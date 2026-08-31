using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.WebSockets;
using System.Reflection;
using System.Text;
using System.Text.Json;
using GDotnet.Reader.Api.DAL;
using GDotnet.Reader.Api.DAL.Communication;
using GDotnet.Reader.Api.Protocol.Gx;

namespace RfidReads;

public partial class FormView : Form
{
    // Java服务相关
    private Process javaProcess;
    private RichTextBox txtLog;
    private Button btnStart;
    private Button btnStop;
    private Button btnClear;
    private Label lblStatus;
    private System.Windows.Forms.Timer statusTimer;
    private string tempDirectory;
    private string javaPath;
    private string jarPath;
    private string dllDirectory;
    private SplitContainer mainSplit;
    private SplitContainer leftSplit;      // 标签列表/日志 上下均分
    
    // RFID相关
    private GClient rfidClient;
    private bool isRfidReading = false;
    private List<string> rfidTagList = new List<string>();
    private TextBox txtEpc;
    private TextBox txtTid;
    private TextBox txtAntenna;
    private TextBox txtRssi;
    private ListBox lstTags;
    private Label lblRfidStatus;
    private Button btnRfidStart;
    private Button btnRfidStop;
    private Label lblTagCount;
    private RichTextBox txtRfidLog;

    // WebSocket 相关
    private const int WsPort = 45000;
    private const int WsMaxSubscribers = 5;
    private HttpListener wsListener;
    private CancellationTokenSource wsCts;
    private readonly object wsLock = new object();
    private readonly List<WebSocket> wsSubscribers = new List<WebSocket>();
    private Label lblWsStatus;

    // 模拟读卡（无设备时测试 WebSocket）
    private System.Windows.Forms.Timer simTimer;
    private Button btnSimulate;
    private readonly Random simRandom = new Random();
    private readonly List<string> simTagPool = new List<string>();

    public FormView()
    {
        // 加载应用图标（标题栏/任务栏/Alt-Tab），app.ico 以嵌入资源打包
        using (Stream iconStream = Assembly.GetExecutingAssembly().GetManifestResourceStream("RfidReads.app.ico"))
        {
            if (iconStream != null)
            {
                this.Icon = new Icon(iconStream);
            }
        }

        tempDirectory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "libs");
        dllDirectory = Path.Combine(tempDirectory);
        javaPath = Path.Combine(tempDirectory, "runtime", "bin", "java.exe");
        jarPath = Path.Combine(tempDirectory, "ds-sdk-admin.jar");
        InitializeComponent();
        InitializeCustomComponents();
        
        // 窗口加载时设置分割比例为各占一半
        this.Load += FormView_Load;
        
        // 窗口大小变化时保持分割比例（可选，如果希望固定各占一半则启用）
        // this.Resize += FormView_Resize;
        
        // 窗口关闭事件
        this.FormClosing += MainForm_FormClosing;
    }

    private void FormView_Load(object sender, EventArgs e)
    {
        // 延迟一帧设置分割距离，确保窗体已经完全初始化
        this.BeginInvoke(new Action(() =>
        {
            if (mainSplit != null && this.WindowState != FormWindowState.Minimized)
            {
                // 计算有效的分割距离
                int halfWidth = this.ClientSize.Width / 2;
                int minDistance = mainSplit.Panel1MinSize;
                int maxDistance = this.ClientSize.Width - mainSplit.Panel2MinSize;
                
                // 确保分割距离在有效范围内
                if (halfWidth < minDistance)
                    halfWidth = minDistance;
                if (halfWidth > maxDistance)
                    halfWidth = maxDistance;
                    
                mainSplit.SplitterDistance = halfWidth;
            }

            // 左侧：标签列表与读取日志上下各占一半
            if (leftSplit != null && this.WindowState != FormWindowState.Minimized)
            {
                int halfHeight = leftSplit.Height / 2;
                int minH = leftSplit.Panel1MinSize;
                int maxH = leftSplit.Height - leftSplit.Panel2MinSize;
                if (halfHeight < minH) halfHeight = minH;
                if (halfHeight > maxH) halfHeight = maxH;
                leftSplit.SplitterDistance = halfHeight;
            }
        }));
    }

    // 如果希望始终保持各占一半，取消注释此方法
    private void FormView_Resize(object sender, EventArgs e)
    {
        if (mainSplit != null && this.WindowState != FormWindowState.Minimized)
        {
            int halfWidth = this.ClientSize.Width / 2;
            int minDistance = mainSplit.Panel1MinSize;
            int maxDistance = this.ClientSize.Width - mainSplit.Panel2MinSize;
            
            if (halfWidth < minDistance)
                halfWidth = minDistance;
            if (halfWidth > maxDistance)
                halfWidth = maxDistance;
                
            mainSplit.SplitterDistance = halfWidth;
        }
    }

    private void InitializeCustomComponents()
    {
        // ========== 主布局：左右分栏 ==========
        mainSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            // 先设置一个默认值，稍后在 Load 事件中重新设置
            SplitterDistance = 400,
            BackColor = Color.FromArgb(240, 240, 240),
            FixedPanel = FixedPanel.None,
            IsSplitterFixed = false
        };

        // ============================================
        // ========== 左侧面板：RFID读取器 ==========
        // ============================================
        Panel leftPanel = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(10),
            BackColor = Color.White,
            AutoScroll = true
        };

        // 标题
        Label lblLeftTitle = new Label
        {
            Text = "📡单标签读取器",
            Dock = DockStyle.Top,
            Height = 35,
            Font = new Font("微软雅黑", 14, FontStyle.Bold),
            ForeColor = Color.FromArgb(52, 73, 94),
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(5, 0, 0, 0)
        };

        // ---- 控制按钮行 ----
        FlowLayoutPanel controlFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 90, // 允许控件换行成两行
            Padding = new Padding(0, 5, 0, 5),
            FlowDirection = FlowDirection.LeftToRight
        };

        btnRfidStart = new Button
        {
            Text = "▶ 开始读卡",
            Size = new Size(110, 35),
            BackColor = Color.FromArgb(46, 204, 113),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("微软雅黑", 10, FontStyle.Bold)
        };
        btnRfidStart.Click += BtnRfidStart_Click;

        btnRfidStop = new Button
        {
            Text = "⏹ 停止读卡",
            Size = new Size(110, 35),
            BackColor = Color.FromArgb(231, 76, 60),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("微软雅黑", 10, FontStyle.Bold),
            Enabled = false
        };
        btnRfidStop.Click += BtnRfidStop_Click;

#if DEBUG
        // 模拟读卡按钮（无设备时测试 WebSocket 广播）——仅 Debug 版本显示，Release 不生成
        btnSimulate = new Button
        {
            Text = "🧪 模拟读卡",
            Size = new Size(110, 35),
            BackColor = Color.FromArgb(155, 89, 182),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("微软雅黑", 10, FontStyle.Bold)
        };
        btnSimulate.Click += BtnSimulate_Click;

        simTimer = new System.Windows.Forms.Timer { Interval = 2000 };
        simTimer.Tick += SimTimer_Tick;
#endif

        lblRfidStatus = new Label
        {
            Text = "⚪ 未连接",
            Size = new Size(120, 35),
            Font = new Font("微软雅黑", 10, FontStyle.Bold),
            ForeColor = Color.Gray,
            TextAlign = ContentAlignment.MiddleLeft
        };

        lblWsStatus = new Label
        {
            Text = "🌐 WS:未启动",
            Size = new Size(220, 35),
            Font = new Font("微软雅黑", 9, FontStyle.Bold),
            ForeColor = Color.Gray,
            TextAlign = ContentAlignment.MiddleLeft
        };

        controlFlow.Controls.AddRange(new Control[] { btnRfidStart, btnRfidStop,
#if DEBUG
            btnSimulate,
#endif
            lblRfidStatus, lblWsStatus });

        // ---- 标签数据显示 ----
        GroupBox gbTagData = new GroupBox
        {
            Text = " 当前标签数据 ",
            Dock = DockStyle.Top,
            Height = 130,
            Font = new Font("微软雅黑", 9, FontStyle.Bold),
            Padding = new Padding(10)
        };

        TableLayoutPanel dataTable = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 3,
            Padding = new Padding(5),
            BackColor = Color.White
        };

        dataTable.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 60));
        dataTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
        dataTable.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 60));
        dataTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));

        // EPC
        dataTable.Controls.Add(new Label { Text = "EPC:", Font = new Font("微软雅黑", 9), TextAlign = ContentAlignment.MiddleRight }, 0, 0);
        txtEpc = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, Font = new Font("Consolas", 10), BackColor = Color.FromArgb(245, 245, 245), BorderStyle = BorderStyle.FixedSingle };
        dataTable.Controls.Add(txtEpc, 1, 0);

        // TID
        dataTable.Controls.Add(new Label { Text = "TID:", Font = new Font("微软雅黑", 9), TextAlign = ContentAlignment.MiddleRight }, 2, 0);
        txtTid = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, Font = new Font("Consolas", 10), BackColor = Color.FromArgb(245, 245, 245), BorderStyle = BorderStyle.FixedSingle };
        dataTable.Controls.Add(txtTid, 3, 0);

        // 天线
        dataTable.Controls.Add(new Label { Text = "天线:", Font = new Font("微软雅黑", 9), TextAlign = ContentAlignment.MiddleRight }, 0, 1);
        txtAntenna = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, Font = new Font("Consolas", 10), BackColor = Color.FromArgb(245, 245, 245), BorderStyle = BorderStyle.FixedSingle };
        dataTable.Controls.Add(txtAntenna, 1, 1);

        // RSSI
        dataTable.Controls.Add(new Label { Text = "RSSI:", Font = new Font("微软雅黑", 9), TextAlign = ContentAlignment.MiddleRight }, 2, 1);
        txtRssi = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, Font = new Font("Consolas", 10), BackColor = Color.FromArgb(245, 245, 245), BorderStyle = BorderStyle.FixedSingle };
        dataTable.Controls.Add(txtRssi, 3, 1);

        // 标签计数
        lblTagCount = new Label
        {
            Text = "📊 已读取: 0 个标签",
            Dock = DockStyle.Fill,
            Font = new Font("微软雅黑", 10, FontStyle.Bold),
            ForeColor = Color.FromArgb(52, 73, 94),
            TextAlign = ContentAlignment.MiddleLeft
        };
        dataTable.Controls.Add(lblTagCount, 0, 2);
        dataTable.SetColumnSpan(lblTagCount, 4);

        gbTagData.Controls.Add(dataTable);

        // ---- 标签列表 ----
        GroupBox gbTagList = new GroupBox
        {
            Text = " 📋 标签列表 ",
            Dock = DockStyle.Fill,
            Font = new Font("微软雅黑", 9, FontStyle.Bold),
            Padding = new Padding(10)
        };

        lstTags = new ListBox
        {
            Dock = DockStyle.Fill,
            Font = new Font("Consolas", 10),
            BackColor = Color.FromArgb(250, 250, 250),
            ForeColor = Color.FromArgb(44, 62, 80),
            BorderStyle = BorderStyle.FixedSingle,
            IntegralHeight = false
        };
        lstTags.SelectedIndexChanged += LstTags_SelectedIndexChanged;

        gbTagList.Controls.Add(lstTags);

        // ---- RFID日志 ----
        GroupBox gbRfidLog = new GroupBox
        {
            Text = " 📝 读取日志 ",
            Dock = DockStyle.Fill,
            Font = new Font("微软雅黑", 9, FontStyle.Bold),
            Padding = new Padding(10)
        };

        txtRfidLog = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            Font = new Font("Consolas", 9),
            BackColor = Color.FromArgb(44, 62, 80),
            ForeColor = Color.LightGreen,
            BorderStyle = BorderStyle.None
        };

        gbRfidLog.Controls.Add(txtRfidLog);

        // 标签列表与读取日志：SplitContainer 上下各占一半（可拖动调整）
        leftSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            FixedPanel = FixedPanel.None,
            SplitterWidth = 6,
            BackColor = Color.White
        };
        leftSplit.Panel1.Controls.Add(gbTagList);
        leftSplit.Panel2.Controls.Add(gbRfidLog);

        // 组装左侧面板
        leftPanel.Controls.Add(leftSplit);
        leftPanel.Controls.Add(gbTagData);
        leftPanel.Controls.Add(controlFlow);
        leftPanel.Controls.Add(lblLeftTitle);

        // ============================================
        // ========== 右侧面板：Java服务管理 ==========
        // ============================================
        Panel rightPanel = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(10),
            BackColor = Color.FromArgb(248, 249, 250),
            AutoScroll = true
        };

        // 标题
        Label lblRightTitle = new Label
        {
            Text = "⚙️批量读写服务管理",
            Dock = DockStyle.Top,
            Height = 35,
            Font = new Font("微软雅黑", 14, FontStyle.Bold),
            ForeColor = Color.FromArgb(52, 73, 94),
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(5, 0, 0, 0)
        };

        // ---- 服务状态面板 ----
        GroupBox gbServiceStatus = new GroupBox
        {
            Text = " 📊 服务状态 ",
            Dock = DockStyle.Top,
            Height = 80,
            Font = new Font("微软雅黑", 9, FontStyle.Bold),
            Padding = new Padding(10)
        };

        TableLayoutPanel statusTable = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Padding = new Padding(5)
        };
        statusTable.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 80));
        statusTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        statusTable.Controls.Add(new Label { Text = "状态:", Font = new Font("微软雅黑", 10), TextAlign = ContentAlignment.MiddleRight }, 0, 0);
        lblStatus = new Label
        {
            Text = "⛔ 未启动",
            Font = new Font("微软雅黑", 10, FontStyle.Bold),
            ForeColor = Color.Red,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        };
        statusTable.Controls.Add(lblStatus, 1, 0);

        gbServiceStatus.Controls.Add(statusTable);

        // ---- 服务控制按钮 ----
        GroupBox gbControl = new GroupBox
        {
            Text = " 🎮 服务控制 ",
            Dock = DockStyle.Top,
            Height = 100,
            Font = new Font("微软雅黑", 9, FontStyle.Bold),
            Padding = new Padding(10)
        };

        FlowLayoutPanel controlPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(5),
            FlowDirection = FlowDirection.LeftToRight
        };

        btnStart = new Button
        {
            Text = "▶ 启动服务",
            Size = new Size(120, 40),
            BackColor = Color.FromArgb(46, 204, 113),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("微软雅黑", 10, FontStyle.Bold)
        };
        btnStart.Click += BtnStart_Click;

        btnStop = new Button
        {
            Text = "⏹ 停止服务",
            Size = new Size(120, 40),
            BackColor = Color.FromArgb(231, 76, 60),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("微软雅黑", 10, FontStyle.Bold),
            Enabled = false
        };
        btnStop.Click += BtnStop_Click;

        btnClear = new Button
        {
            Text = "🗑 清空日志",
            Size = new Size(120, 40),
            BackColor = Color.FromArgb(149, 165, 166),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("微软雅黑", 10, FontStyle.Bold)
        };
        btnClear.Click += (s, e) => txtLog.Clear();

        controlPanel.Controls.AddRange(new Control[] { btnStart, btnStop, btnClear });

        gbControl.Controls.Add(controlPanel);

        // ---- 服务信息 ----
        GroupBox gbInfo = new GroupBox
        {
            Text = " ℹ️ 服务信息 ",
            Dock = DockStyle.Top,
            Height = 100,
            Font = new Font("微软雅黑", 9, FontStyle.Bold),
            Padding = new Padding(10)
        };

        TableLayoutPanel infoTable = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            Padding = new Padding(5)
        };
        infoTable.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 70));
        infoTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        infoTable.Controls.Add(new Label { Text = "PID:", Font = new Font("微软雅黑", 9), TextAlign = ContentAlignment.MiddleRight }, 0, 0);
        Label lblPid = new Label { Text = "-", Font = new Font("Consolas", 9), Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        infoTable.Controls.Add(lblPid, 1, 0);

        infoTable.Controls.Add(new Label { Text = "端口:", Font = new Font("微软雅黑", 9), TextAlign = ContentAlignment.MiddleRight }, 0, 1);
        Label lblPort = new Label { Text = "8000", Font = new Font("Consolas", 9), Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        infoTable.Controls.Add(lblPort, 1, 1);

        gbInfo.Controls.Add(infoTable);

        // ---- Java日志 ----
        GroupBox gbLog = new GroupBox
        {
            Text = " 📝 Java 日志 ",
            Dock = DockStyle.Fill,
            Font = new Font("微软雅黑", 9, FontStyle.Bold),
            Padding = new Padding(10)
        };

        txtLog = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            Font = new Font("Consolas", 9),
            BackColor = Color.FromArgb(44, 62, 80),
            ForeColor = Color.LightGreen,
            BorderStyle = BorderStyle.None
        };

        gbLog.Controls.Add(txtLog);

        // 组装右侧面板
        rightPanel.Controls.Add(gbLog);
        rightPanel.Controls.Add(gbInfo);
        rightPanel.Controls.Add(gbControl);
        rightPanel.Controls.Add(gbServiceStatus);
        rightPanel.Controls.Add(lblRightTitle);

        // ========== 组装主界面 ==========
        mainSplit.Panel1.Controls.Add(leftPanel);
        mainSplit.Panel2.Controls.Add(rightPanel);

        this.Controls.Add(mainSplit);
        this.Text = "RFID 标签读取器 - 服务管理";
        this.Size = new Size(1200, 700);
        this.MinimumSize = new Size(900, 500);

        // 状态定时器
        statusTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        statusTimer.Tick += StatusTimer_Tick;

        // 启动时解压资源
        ExtractResources();
    }

    // ========== RFID控制方法 ==========

    private void BtnRfidStart_Click(object sender, EventArgs e)
    {
        StopSimulate(); // 启动真实读卡前先停止模拟模式
        try
        {
            List<string> devList = GClient.GetUsbHidList();
            if (devList == null || devList.Count == 0)
            {
                AppendRfidLog("❌ 未检测到RFID读写器，请确认设备已连接", Color.Red);
                MessageBox.Show("未检测到RFID读写器，请确认设备已连接", "提示", 
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            AppendRfidLog($"✅ 检测到 {devList.Count} 个RFID设备", Color.Cyan);
            foreach (var dev in devList)
            {
                AppendRfidLog($"   📟 设备: {dev}", Color.Cyan);
            }

            rfidClient = new GClient();
            eConnectionAttemptEventStatusType status;
            
            if (rfidClient.OpenUsbHid(devList[0], IntPtr.Zero, 3000, out status))
            {
                AppendRfidLog("✅ RFID读写器连接成功", Color.Green);
                lblRfidStatus.Text = "🟢 已连接";
                lblRfidStatus.ForeColor = Color.Green;

                rfidClient.OnEncapedTagEpcLog += OnTagRead;
                rfidClient.OnEncapedTagEpcOver += OnTagReadOver;

                MsgBaseStop msgBaseStop = new MsgBaseStop();
                rfidClient.SendSynMsg(msgBaseStop);

                MsgBaseInventoryEpc msgBaseInventoryEpc = new MsgBaseInventoryEpc();
                msgBaseInventoryEpc.AntennaEnable = (uint)(eAntennaNo._1 | eAntennaNo._2 | eAntennaNo._3 | eAntennaNo._4);
                msgBaseInventoryEpc.InventoryMode = (byte)eInventoryMode.Inventory;
                msgBaseInventoryEpc.ReadTid = new ParamEpcReadTid();
                msgBaseInventoryEpc.ReadTid.Mode = (byte)eParamTidMode.Auto;
                msgBaseInventoryEpc.ReadTid.Len = 6;

                rfidClient.SendSynMsg(msgBaseInventoryEpc);
                if (msgBaseInventoryEpc.RtCode == 0)
                {
                    isRfidReading = true;
                    btnRfidStart.Enabled = false;
                    btnRfidStop.Enabled = true;
                    AppendRfidLog("🔄 开始读取RFID标签...", Color.Yellow);
                    StartWebSocketServer();
                }
                else
                {
                    AppendRfidLog($"❌ 启动读取失败: {msgBaseInventoryEpc.RtCode}", Color.Red);
                }
            }
            else
            {
                AppendRfidLog($"❌ RFID读写器连接失败: {status}", Color.Red);
                lblRfidStatus.Text = "🔴 连接失败";
                lblRfidStatus.ForeColor = Color.Red;
            }
        }
        catch (Exception ex)
        {
            AppendRfidLog($"❌ RFID启动错误: {ex.Message}", Color.Red);
            MessageBox.Show($"启动RFID读取失败: {ex.Message}", "错误", 
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void BtnRfidStop_Click(object sender, EventArgs e)
    {
        StopRfidReading();
    }

    private void StopRfidReading()
    {
        try
        {
            if (rfidClient != null)
            {
                MsgBaseStop msgBaseStop = new MsgBaseStop();
                rfidClient.SendSynMsg(msgBaseStop);
                isRfidReading = false;
                AppendRfidLog("⏹ RFID读取已停止", Color.Orange);
                rfidClient.Close();
            }
        }
        catch (Exception ex)
        {
            AppendRfidLog($"❌ 停止RFID读取错误: {ex.Message}", Color.Red);
        }
        finally
        {
            btnRfidStart.Enabled = true;
            btnRfidStop.Enabled = false;
            lblRfidStatus.Text = "🟡 已停止";
            lblRfidStatus.ForeColor = Color.Orange;
            StopWebSocketServer();
        }
    }

    // ========== RFID事件回调 ==========

    private void OnTagRead(EncapedLogBaseEpcInfo msg)
    {
        if (msg == null || msg.logBaseEpcInfo.Result != 0)
            return;

        string epc = msg.logBaseEpcInfo.Epc;
        string tid = msg.logBaseEpcInfo.Tid;
        string antId = msg.logBaseEpcInfo.AntId.ToString();
        string rssi = msg.logBaseEpcInfo.Rssi.ToString() ?? "N/A";
        string timestamp = DateTime.Now.ToString("HH:mm:ss.fff");

        if (this.InvokeRequired)
        {
            this.Invoke(new Action(() => UpdateTagDisplay(epc, tid, antId, rssi, timestamp)));
            return;
        }

        UpdateTagDisplay(epc, tid, antId, rssi, timestamp);
    }

    private void UpdateTagDisplay(string epc, string tid, string antId, string rssi, string timestamp)
    {
        txtEpc.Text = epc;
        txtTid.Text = tid;
        txtAntenna.Text = antId;
        txtRssi.Text = rssi;

        string tagInfo = $"{timestamp} │ 天线{antId} │ EPC:{epc}";
        if (!rfidTagList.Contains(epc))
        {
            rfidTagList.Add(epc);
            lstTags.Items.Add(tagInfo);
            lstTags.TopIndex = lstTags.Items.Count - 1;
            lblTagCount.Text = $"📊 已读取: {rfidTagList.Count} 个标签";

            AppendRfidLog($"📡 读到标签 │ EPC:{epc} │ TID:{tid} │ 天线:{antId} │ RSSI:{rssi}", Color.LightGreen);
            BroadcastTagInfo(epc, tid, antId, rssi, timestamp, true);
        }
        else
        {
            // 更新列表中的时间戳
            int index = rfidTagList.IndexOf(epc);
            if (index >= 0 && index < lstTags.Items.Count)
            {
                lstTags.Items[index] = tagInfo;
            }
            AppendRfidLog($"🔄 重复读取: {epc}", Color.Gray);
            BroadcastTagInfo(epc, tid, antId, rssi, timestamp, false);
        }
    }

    private void OnTagReadOver(EncapedLogBaseEpcOver msg)
    {
        if (this.InvokeRequired)
        {
            this.Invoke(new Action(() => AppendRfidLog("✅ 一轮标签读取完成", Color.Cyan)));
            return;
        }
        AppendRfidLog("✅ 一轮标签读取完成", Color.Cyan);
    }

    private void LstTags_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (lstTags.SelectedItem != null)
        {
            string selected = lstTags.SelectedItem.ToString();
            // 可以在这里显示详细信息
        }
    }

    private void AppendRfidLog(string message, Color color)
    {
        if (string.IsNullOrEmpty(message)) return;

        if (txtRfidLog.InvokeRequired)
        {
            txtRfidLog.Invoke(new Action(() => AppendRfidLog(message, color)));
            return;
        }

        string timestamp = DateTime.Now.ToString("HH:mm:ss");
        txtRfidLog.SelectionStart = txtRfidLog.TextLength;
        txtRfidLog.SelectionColor = color;
        txtRfidLog.AppendText($"[{timestamp}] {message}\n");
        txtRfidLog.ScrollToCaret();
    }

    // ========== 模拟读卡（无设备测试 WebSocket） ==========

    private void BtnSimulate_Click(object sender, EventArgs e)
    {
        if (simTimer == null) return; // Release 版本未创建模拟组件
        if (simTimer.Enabled) StopSimulate();
        else StartSimulate();
    }

    /// <summary>
    /// 启动模拟读卡：每 2 秒生成一条随机标签数据，走与真实读卡相同的处理管道
    /// （刷新界面 + WebSocket 广播），用于无设备时测试。
    /// </summary>
    private void StartSimulate()
    {
        if (simTimer == null || simTimer.Enabled) return; // Release 版本未创建模拟组件

        simTagPool.Clear();
        simTimer.Start();
        btnSimulate.Text = "⏹ 停止模拟";
        lblRfidStatus.Text = "🟣 模拟中";
        lblRfidStatus.ForeColor = Color.Purple;
        AppendRfidLog("🧪 模拟读卡已启动：每 2 秒生成一条随机标签数据（同时广播到 WebSocket）", Color.Magenta);

        // 无设备也能测试 WebSocket 推送
        StartWebSocketServer();
    }

    private void StopSimulate()
    {
        if (simTimer == null || !simTimer.Enabled)
        {
            return;
        }

        simTimer.Stop();
        btnSimulate.Text = "🧪 模拟读卡";
        AppendRfidLog("⏹ 模拟读卡已停止", Color.Orange);

        if (!isRfidReading)
        {
            lblRfidStatus.Text = "⚪ 未连接";
            lblRfidStatus.ForeColor = Color.Gray;
            StopWebSocketServer();
        }
    }

    private void SimTimer_Tick(object sender, EventArgs e)
    {
        string epc;
        // 一半概率生成新标签，一半概率从池中随机取旧标签（模拟重复读取）
        if (simTagPool.Count == 0 || (simTagPool.Count < 6 && simRandom.Next(100) < 50))
        {
            epc = GenerateSimEpc();
            simTagPool.Add(epc);
        }
        else
        {
            epc = simTagPool[simRandom.Next(simTagPool.Count)];
        }

        string tid = GenerateSimHex(24);                                // 模拟 24 位 TID
        string antId = (simRandom.Next(4) + 1).ToString();              // 天线 1~4
        string rssi = $"-{simRandom.Next(31, 70)}";                     // RSSI -31 ~ -69 dBm
        string timestamp = DateTime.Now.ToString("HH:mm:ss.fff");

        // 与真实读卡共用同一处理管道：内部会刷新 UI 并做 WebSocket 广播
        UpdateTagDisplay(epc, tid, antId, rssi, timestamp);
    }

    private string GenerateSimEpc()
    {
        // 模拟 EPC Gen2 格式：E280/E200 开头 + 16 位随机 HEX
        string prefix = simRandom.Next(2) == 0 ? "E280" : "E200";
        return prefix + GenerateSimHex(16);
    }

    private string GenerateSimHex(int length)
    {
        const string hexChars = "0123456789ABCDEF";
        var sb = new StringBuilder(length);
        for (int i = 0; i < length; i++)
        {
            sb.Append(hexChars[simRandom.Next(hexChars.Length)]);
        }
        return sb.ToString();
    }

    // ========== WebSocket 服务 ==========

    /// <summary>
    /// 启动 WebSocket 服务（端口 45000），标签数据将广播给所有订阅者（最多 5 个）。
    /// </summary>
    private void StartWebSocketServer()
    {
        if (wsListener != null && wsListener.IsListening)
        {
            AppendRfidLog($"🌐 WebSocket 服务已在运行 (端口 {WsPort})", Color.Cyan);
            return;
        }

        try
        {
            wsCts = new CancellationTokenSource();
            wsListener = new HttpListener();

            try
            {
                // 绑定所有网卡，允许局域网订阅（需要管理员权限或已配置 URLACL）
                wsListener.Prefixes.Add($"http://+:{WsPort}/");
                wsListener.Start();
                AppendRfidLog($"🌐 WebSocket 服务已启动: ws://<本机IP>:{WsPort}/ 或 ws://localhost:{WsPort}/", Color.Cyan);
            }
            catch (HttpListenerException)
            {
                // 无权限时降级为仅本机访问
                wsListener.Close();
                wsListener = new HttpListener();
                wsListener.Prefixes.Add($"http://localhost:{WsPort}/");
                wsListener.Start();
                AppendRfidLog($"🌐 WebSocket 服务已启动(仅本机): ws://localhost:{WsPort}/", Color.Cyan);
            }

            _ = Task.Run(() => AcceptLoopAsync(wsCts.Token));
            UpdateWsStatus();
        }
        catch (Exception ex)
        {
            AppendRfidLog($"❌ WebSocket 服务启动失败: {ex.Message}", Color.Red);
            wsListener = null;
        }
    }

    /// <summary>
    /// 接受连接循环：校验 WebSocket 请求，超过最大订阅数则拒绝。
    /// </summary>
    private async Task AcceptLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested && wsListener != null && wsListener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await wsListener.GetContextAsync();
            }
            catch
            {
                break; // 监听器已停止
            }

            if (!context.Request.IsWebSocketRequest)
            {
                context.Response.StatusCode = 400;
                context.Response.Close();
                continue;
            }

            WebSocket socket;
            try
            {
                socket = (await context.AcceptWebSocketAsync(null)).WebSocket;
            }
            catch
            {
                context.Response.Close();
                continue;
            }

            bool accepted = false;
            lock (wsLock)
            {
                if (wsSubscribers.Count < WsMaxSubscribers)
                {
                    wsSubscribers.Add(socket);
                    accepted = true;
                }
            }

            if (!accepted)
            {
                // 超过最大订阅数，推送提示后拒绝连接
                try
                {
                    byte[] reject = Encoding.UTF8.GetBytes($"{{\"error\":\"订阅者数量已达上限({WsMaxSubscribers})\"}}");
                    await socket.SendAsync(new ArraySegment<byte>(reject), WebSocketMessageType.Text, true, CancellationToken.None);
                    await socket.CloseAsync(WebSocketCloseStatus.PolicyViolation, "max subscribers reached", CancellationToken.None);
                }
                catch { }
                socket.Dispose();
                AppendRfidLog($"⚠️ WebSocket 订阅者已满({WsMaxSubscribers})，已拒绝新连接", Color.Orange);
                continue;
            }

            UpdateWsStatus();
            AppendRfidLog($"🔌 WebSocket 新订阅者接入 (当前 {GetSubscriberCount()}/{WsMaxSubscribers})", Color.Cyan);
            _ = Task.Run(() => ReceiveLoopAsync(socket));
        }
    }

    /// <summary>
    /// 订阅者接收循环：保持连接活跃，处理关闭帧，断开时自动移除。
    /// </summary>
    private async Task ReceiveLoopAsync(WebSocket socket)
    {
        var buffer = new byte[1024];
        try
        {
            while (socket.State == WebSocketState.Open)
            {
                WebSocketReceiveResult result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
                    break;
                }
                // 忽略客户端发来的其他消息（可扩展为心跳/指令）
            }
        }
        catch { }
        finally
        {
            bool removed;
            lock (wsLock) { removed = wsSubscribers.Remove(socket); }
            socket.Dispose();
            if (removed)
            {
                UpdateWsStatus();
                AppendRfidLog($"🔌 WebSocket 订阅者断开 (当前 {GetSubscriberCount()}/{WsMaxSubscribers})", Color.Orange);
            }
        }
    }

    /// <summary>
    /// 将标签读取数据以 JSON 广播给所有在线订阅者。
    /// 消息格式: {"epc":"...","tid":"...","antenna":"1","rssi":"-50","timestamp":"HH:mm:ss.fff","isNew":true}
    /// </summary>
    private void BroadcastTagInfo(string epc, string tid, string antId, string rssi, string timestamp, bool isNew)
    {
        List<WebSocket> targets;
        lock (wsLock)
        {
            targets = wsSubscribers.Where(s => s.State == WebSocketState.Open).ToList();
        }
        if (targets.Count == 0) return;

        string payload = JsonSerializer.Serialize(new { epc, tid, antenna = antId, rssi, timestamp, isNew });
        byte[] data = Encoding.UTF8.GetBytes(payload);
        foreach (WebSocket socket in targets)
        {
            _ = SendSafeAsync(socket, (byte[])data.Clone());
        }
    }

    private async Task SendSafeAsync(WebSocket socket, byte[] data)
    {
        try
        {
            if (socket.State == WebSocketState.Open)
            {
                await socket.SendAsync(new ArraySegment<byte>(data), WebSocketMessageType.Text, true, CancellationToken.None);
            }
        }
        catch
        {
            bool removed;
            lock (wsLock) { removed = wsSubscribers.Remove(socket); }
            if (removed)
            {
                UpdateWsStatus();
                AppendRfidLog("🔌 WebSocket 订阅者异常断开", Color.Orange);
            }
        }
    }

    /// <summary>
    /// 停止 WebSocket 服务并断开所有订阅者。
    /// </summary>
    private void StopWebSocketServer()
    {
        try
        {
            if (wsCts != null)
            {
                wsCts.Cancel();
                wsCts.Dispose();
                wsCts = null;
            }

            if (wsListener != null)
            {
                if (wsListener.IsListening) wsListener.Stop();
                wsListener.Close();
                wsListener = null;
            }

            List<WebSocket> sockets;
            lock (wsLock)
            {
                sockets = new List<WebSocket>(wsSubscribers);
                wsSubscribers.Clear();
            }
            foreach (WebSocket socket in sockets)
            {
                try { socket.Abort(); } catch { }
                try { socket.Dispose(); } catch { }
            }

            UpdateWsStatus();
            if (sockets.Count > 0)
            {
                AppendRfidLog($"⏹ WebSocket 服务已停止，已断开 {sockets.Count} 个订阅者", Color.Orange);
            }
        }
        catch (Exception ex)
        {
            AppendRfidLog($"❌ 停止 WebSocket 服务错误: {ex.Message}", Color.Red);
        }
    }

    private int GetSubscriberCount()
    {
        lock (wsLock) { return wsSubscribers.Count; }
    }

    private void UpdateWsStatus()
    {
        try
        {
            if (lblWsStatus.InvokeRequired)
            {
                lblWsStatus.BeginInvoke(new Action(UpdateWsStatus));
                return;
            }

            bool running = wsListener != null && wsListener.IsListening;
            if (running)
            {
                int count = GetSubscriberCount();
                lblWsStatus.Text = $"🌐 WS:{WsPort} 订阅:{count}/{WsMaxSubscribers}";
                lblWsStatus.ForeColor = count >= WsMaxSubscribers ? Color.OrangeRed : Color.Green;
            }
            else
            {
                lblWsStatus.Text = "🌐 WS:未启动";
                lblWsStatus.ForeColor = Color.Gray;
            }
        }
        catch (ObjectDisposedException) { }
    }

    // ========== Java服务管理代码 ==========

    private void ExtractResources()
    {
        try
        {
            AppendLog("📦 正在解压运行时环境...", Color.Orange);
            
            if (Directory.Exists(tempDirectory) && File.Exists(javaPath) && File.Exists(jarPath))
            {
                AppendLog("✅ 检测到已存在的运行时环境", Color.Cyan);
                return;
            }

            if (Directory.Exists(tempDirectory))
            {
                try { Directory.Delete(tempDirectory, true); }
                catch 
                { 
                    tempDirectory = Path.Combine(Path.GetTempPath(), "JavaService_" + Guid.NewGuid().ToString("N"));
                    dllDirectory = Path.Combine(tempDirectory, "dlls");
                    javaPath = Path.Combine(tempDirectory, "runtime", "bin", "java.exe");
                    jarPath = Path.Combine(tempDirectory, "ds-sdk-admin.jar");
                }
            }

            Directory.CreateDirectory(tempDirectory);
            Directory.CreateDirectory(dllDirectory);

            // 提取资源
            string jreZipPath = Path.Combine(tempDirectory, "jre.zip");
            ExtractEmbeddedResource("JavaServiceMonitor.Resources.jre.zip", jreZipPath);
            
            if (File.Exists(jreZipPath))
            {
                AppendLog("📦 正在解压JRE...", Color.Orange);
                ZipFile.ExtractToDirectory(jreZipPath, tempDirectory);
                File.Delete(jreZipPath);
                AppendLog("✅ JRE解压完成", Color.Green);
            }

            string jarOutputPath = Path.Combine(tempDirectory, "ds-sdk-admin.jar");
            ExtractEmbeddedResource("JavaServiceMonitor.Resources.ds-sdk-admin.jar", jarOutputPath);
            ExtractDllFiles();

            AppendLog("✅ 运行时环境解压完成", Color.Green);
        }
        catch (Exception ex)
        {
            AppendLog($"❌ 解压资源失败: {ex.Message}", Color.Red);
        }
    }

    private void ExtractDllFiles()
    {
        try
        {
            string[] resources = Assembly.GetExecutingAssembly().GetManifestResourceNames();
            foreach (string resourceName in resources)
            {
                if (resourceName.EndsWith(".dll") && resourceName.Contains("Resources.dlls"))
                {
                    string dllName = resourceName.Replace("JavaServiceMonitor.Resources.dlls.", "");
                    string outputPath = Path.Combine(dllDirectory, dllName);
                    ExtractEmbeddedResource(resourceName, outputPath);
                }
            }
            AppendLog("✅ DLL文件提取完成", Color.Green);
        }
        catch (Exception ex)
        {
            AppendLog($"❌ 提取DLL失败: {ex.Message}", Color.Red);
            throw;
        }
    }

    private void ExtractEmbeddedResource(string resourceName, string outputPath)
    {
        using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName))
        {
            if (stream == null)
                throw new Exception($"找不到嵌入式资源: {resourceName}");

            string outputDir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(outputDir) && !Directory.Exists(outputDir))
                Directory.CreateDirectory(outputDir);

            using (FileStream fileStream = new FileStream(outputPath, FileMode.Create, FileAccess.Write))
            {
                stream.CopyTo(fileStream);
            }
        }
    }

    private void BtnStart_Click(object sender, EventArgs e)
    {
        try
        {
            if (!File.Exists(javaPath))
            {
                AppendLog($"❌ 找不到Java执行文件: {javaPath}", Color.Red);
                return;
            }

            ProcessStartInfo startInfo = new ProcessStartInfo
            {
                FileName = javaPath,
                Arguments = $"-Djava.library.path=\"{dllDirectory}\" -jar \"{jarPath}\" --server.port=8000",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = tempDirectory
            };

            javaProcess = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
            javaProcess.OutputDataReceived += (s, args) => { if (!string.IsNullOrEmpty(args.Data)) AppendLog(args.Data, Color.LightGreen); };
            javaProcess.ErrorDataReceived += (s, args) => { if (!string.IsNullOrEmpty(args.Data)) AppendLog(args.Data, Color.LightCoral); };
            javaProcess.Exited += JavaProcess_Exited;

            if (!javaProcess.Start())
                throw new Exception("进程启动失败");

            javaProcess.BeginOutputReadLine();
            javaProcess.BeginErrorReadLine();

            btnStart.Enabled = false;
            btnStop.Enabled = true;
            lblStatus.Text = "🟢 运行中";
            lblStatus.ForeColor = Color.Green;
            AppendLog("✅ Java服务启动成功", Color.Yellow);
            statusTimer.Start();
        }
        catch (Exception ex)
        {
            AppendLog($"❌ 启动错误: {ex.Message}", Color.Red);
        }
    }

    private void BtnStop_Click(object sender, EventArgs e) => StopJavaProcess();

    private void StopJavaProcess()
    {
        try
        {
            if (javaProcess != null && !javaProcess.HasExited)
            {
                AppendLog("⏹ 正在停止Java服务...", Color.Orange);
                javaProcess.Kill();
                javaProcess.WaitForExit(5000);
                javaProcess.Dispose();
                javaProcess = null;
            }
        }
        catch (Exception ex)
        {
            AppendLog($"❌ 停止服务错误: {ex.Message}", Color.Red);
        }
        finally
        {
            btnStart.Enabled = true;
            btnStop.Enabled = false;
            lblStatus.Text = "⛔ 已停止";
            lblStatus.ForeColor = Color.Red;
            statusTimer.Stop();
        }
    }

    private void JavaProcess_Exited(object sender, EventArgs e)
    {
        if (this.InvokeRequired)
        {
            this.Invoke(new Action(() => JavaProcess_Exited(sender, e)));
            return;
        }

        btnStart.Enabled = true;
        btnStop.Enabled = false;
        lblStatus.Text = "⛔ 已停止";
        lblStatus.ForeColor = Color.Red;
        statusTimer.Stop();
        AppendLog("⏹ Java服务已停止", Color.Yellow);
        javaProcess?.Dispose();
        javaProcess = null;
    }

    private void StatusTimer_Tick(object sender, EventArgs e)
    {
        if (javaProcess != null && !javaProcess.HasExited)
        {
            lblStatus.Text = $"🟢 运行中 (PID: {javaProcess.Id})";
            lblStatus.ForeColor = Color.Green;
        }
    }

    private void AppendLog(string message, Color color)
    {
        if (string.IsNullOrEmpty(message)) return;

        if (txtLog.InvokeRequired)
        {
            txtLog.Invoke(new Action(() => AppendLog(message, color)));
            return;
        }

        string timestamp = DateTime.Now.ToString("HH:mm:ss");
        txtLog.SelectionStart = txtLog.TextLength;
        txtLog.SelectionColor = color;
        txtLog.AppendText($"[{timestamp}] {message}\n");
        txtLog.ScrollToCaret();
    }

    private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
    {
        simTimer?.Stop();
        StopJavaProcess();
        StopRfidReading();
        StopWebSocketServer();
        rfidClient?.Close();
        rfidClient = null;
    }
}