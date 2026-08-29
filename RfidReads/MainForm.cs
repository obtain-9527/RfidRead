using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Windows.Forms;

namespace RfidReads
{
    public class MainForm : Form
    {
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
        private string dllDirectory;  // 添加DLL目录

        public MainForm()
        {
            // 初始化临时目录
            tempDirectory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "libs");
            dllDirectory = Path.Combine(tempDirectory);  // DLL存放目录
            javaPath = Path.Combine(tempDirectory, "runtime", "bin", "java.exe");
            jarPath = Path.Combine(tempDirectory, "ds-sdk-admin.jar");
            InitializeComponent();
            InitializeCustomComponents();
        }
        
        private void InitializeComponent()
        {
            this.Text = "服务监控器(V1.0)";
            this.Size = new Size(800, 600);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.FormClosing += MainForm_FormClosing;
        }

        private void InitializeCustomComponents()
        {
            // 创建顶部控制面板
            Panel topPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 50,
                Padding = new Padding(10),
                BackColor = Color.FromArgb(240, 240, 240)
            };

            // 启动按钮
            btnStart = new Button
            {
                Text = "启动服务",
                Location = new Point(10, 10),
                Size = new Size(100, 30),
                BackColor = Color.LightGreen,
                FlatStyle = FlatStyle.Flat
            };
            btnStart.Click += BtnStart_Click;

            // 停止按钮
            btnStop = new Button
            {
                Text = "停止服务",
                Location = new Point(120, 10),
                Size = new Size(100, 30),
                BackColor = Color.LightCoral,
                FlatStyle = FlatStyle.Flat,
                Enabled = false
            };
            btnStop.Click += BtnStop_Click;

            // 清空日志按钮
            btnClear = new Button
            {
                Text = "清空日志",
                Location = new Point(230, 10),
                Size = new Size(100, 30),
                FlatStyle = FlatStyle.Flat
            };
            btnClear.Click += (s, e) => txtLog.Clear();

            // 状态标签
            lblStatus = new Label
            {
                Text = "状态: 未启动",
                Location = new Point(350, 15),
                AutoSize = true,
                Font = new Font("微软雅黑", 10, FontStyle.Bold),
                ForeColor = Color.Red
            };

            topPanel.Controls.AddRange(new Control[] { btnStart, btnStop, btnClear, lblStatus });

            // 日志文本框
            txtLog = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                Font = new Font("Consolas", 10),
                BackColor = Color.Black,
                ForeColor = Color.LightGreen,
                WordWrap = false
            };

            // 添加控件到窗体
            this.Controls.Add(txtLog);
            this.Controls.Add(topPanel);

            // 状态更新定时器
            statusTimer = new System.Windows.Forms.Timer
            {
                Interval = 1000
            };
            statusTimer.Tick += StatusTimer_Tick;

            // 启动时解压资源
            ExtractResources();
        }

        private void ExtractResources()
        {
            try
            {
                AppendLog("正在解压运行时环境...", Color.Orange);
                
                // 检查是否已解压
                if (Directory.Exists(tempDirectory) && File.Exists(javaPath) && File.Exists(jarPath))
                {
                    AppendLog("检测到已存在的运行时环境", Color.Cyan);
                    return;
                }

                // 如果目录存在但文件不完整，删除重新解压
                if (Directory.Exists(tempDirectory))
                {
                    try
                    {
                        Directory.Delete(tempDirectory, true);
                    }
                    catch
                    {
                        tempDirectory = Path.Combine(Path.GetTempPath(), "JavaServiceMonitor_" + Guid.NewGuid().ToString("N"));
                        dllDirectory = Path.Combine(tempDirectory, "dlls");
                        javaPath = Path.Combine(tempDirectory, "runtime", "bin", "java.exe");
                        jarPath = Path.Combine(tempDirectory, "ds-sdk-admin.jar");
                    }
                }

                Directory.CreateDirectory(tempDirectory);
                Directory.CreateDirectory(dllDirectory);

                // 提取JRE压缩包
                string jreZipPath = Path.Combine(tempDirectory, "jre.zip");
                ExtractEmbeddedResource("JavaServiceMonitor.Resources.jre.zip", jreZipPath);
                
                if (File.Exists(jreZipPath))
                {
                    AppendLog("正在解压JRE...", Color.Orange);
                    ZipFile.ExtractToDirectory(jreZipPath, tempDirectory);
                    File.Delete(jreZipPath);
                    AppendLog("JRE解压完成", Color.Green);
                }
                else
                {
                    throw new Exception("无法提取JRE压缩包");
                }

                // 提取JAR文件
                string jarOutputPath = Path.Combine(tempDirectory, "ds-sdk-admin.jar");
                ExtractEmbeddedResource("JavaServiceMonitor.Resources.ds-sdk-admin.jar", jarOutputPath);
                
                if (File.Exists(jarOutputPath))
                {
                    AppendLog("JAR文件提取完成", Color.Green);
                }
                else
                {
                    throw new Exception("无法提取JAR文件");
                }

                // 【新增】提取DLL文件
                ExtractDllFiles();

                // 验证文件是否存在
                if (File.Exists(javaPath) && File.Exists(jarPath))
                {
                    AppendLog("运行时环境解压完成", Color.Green);
                    AppendLog($"JRE路径: {javaPath}", Color.Cyan);
                    AppendLog($"JAR路径: {jarPath}", Color.Cyan);
                    AppendLog($"DLL目录: {dllDirectory}", Color.Cyan);
                }
                else
                {
                    throw new Exception("解压后文件验证失败");
                }
            }
            catch (Exception ex)
            {
                AppendLog($"解压资源失败: {ex.Message}", Color.Red);
                AppendLog($"详细信息: {ex.StackTrace}", Color.Red);
                MessageBox.Show($"解压运行时环境失败: {ex.Message}\n\n详细信息请查看日志", "错误", 
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // 【新增】提取DLL文件
        private void ExtractDllFiles()
        {
            try
            {
                // 提取所有DLL文件
                string[] dllResources = Assembly.GetExecutingAssembly().GetManifestResourceNames();
                foreach (string resourceName in dllResources)
                {
                    if (resourceName.EndsWith(".dll") && resourceName.Contains("Resources.dlls"))
                    {
                        string dllName = resourceName.Replace("JavaServiceMonitor.Resources.dlls.", "");
                        string outputPath = Path.Combine(dllDirectory, dllName);
                        AppendLog($"提取DLL: {dllName}", Color.Orange);
                        ExtractEmbeddedResource(resourceName, outputPath);
                    }
                }
                
                // 也可以直接提取特定的DLL
                // ExtractEmbeddedResource("JavaServiceMonitor.Resources.dlls.PCOMM.DLL", Path.Combine(dllDirectory, "PCOMM.DLL"));
                // ExtractEmbeddedResource("JavaServiceMonitor.Resources.dlls.其他需要的DLL", Path.Combine(dllDirectory, "其他需要的DLL"));
                
                AppendLog("DLL文件提取完成", Color.Green);
            }
            catch (Exception ex)
            {
                AppendLog($"提取DLL失败: {ex.Message}", Color.Red);
                throw;
            }
        }

        private void ExtractEmbeddedResource(string resourceName, string outputPath)
        {
            try
            {
                using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName))
                {
                    if (stream == null)
                    {
                        throw new Exception($"找不到嵌入式资源: {resourceName}");
                    }

                    string outputDir = Path.GetDirectoryName(outputPath);
                    if (!string.IsNullOrEmpty(outputDir) && !Directory.Exists(outputDir))
                    {
                        Directory.CreateDirectory(outputDir);
                    }

                    using (FileStream fileStream = new FileStream(outputPath, FileMode.Create, FileAccess.Write))
                    {
                        stream.CopyTo(fileStream);
                    }
                }
            }
            catch (Exception ex)
            {
                throw new Exception($"提取资源 {resourceName} 失败: {ex.Message}", ex);
            }
        }

        private void BtnStart_Click(object sender, EventArgs e)
        {
            try
            {
                // 检查文件是否存在
                if (!File.Exists(javaPath))
                {
                    AppendLog($"找不到Java执行文件: {javaPath}", Color.Red);
                    MessageBox.Show($"Java执行文件不存在，请确保资源已正确解压", "错误", 
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                if (!File.Exists(jarPath))
                {
                    AppendLog($"找不到JAR文件: {jarPath}", Color.Red);
                    MessageBox.Show($"JAR文件不存在，请确保资源已正确解压", "错误", 
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                // 启动Java进程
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

                // 设置环境变量 - 关键：添加DLL目录到java.library.path
                string runtimePath = Path.Combine(tempDirectory, "runtime");
                if (Directory.Exists(runtimePath))
                {
                    //startInfo.EnvironmentVariables["JAVA_HOME"] = runtimePath;
                    string binPath = Path.Combine(runtimePath, "bin");
                    if (Directory.Exists(binPath))
                    { 
                        //startInfo.EnvironmentVariables["Path"] = binPath + ";" + dllDirectory + ";" + Environment.GetEnvironmentVariable("Path");
                    }
                }
                // 【关键】设置java.library.path，包含DLL目录
               // string libraryPath = dllDirectory + ";" + Path.Combine(tempDirectory, "runtime", "bin");
               // startInfo.EnvironmentVariables["LD_LIBRARY_PATH"] = libraryPath;
                
                // 如果使用Java 9+，可以通过-D参数设置
                //startInfo.Arguments = $"-Djava.library.path=\"{dllDirectory}\" -jar \"{jarPath}\" --server.port=8000";

                // 显示环境变量用于调试
                AppendLog($"JAVA: {startInfo.FileName}", Color.Cyan);
                AppendLog($"java.library.path: {dllDirectory}", Color.Cyan);
                AppendLog($"启动参数: {startInfo.Arguments}", Color.Cyan);

                javaProcess = new Process
                {
                    StartInfo = startInfo,
                    EnableRaisingEvents = true
                };

                // 异步读取输出
                javaProcess.OutputDataReceived += (s, args) =>
                {
                    if (!string.IsNullOrEmpty(args.Data))
                    {
                        AppendLog(args.Data, Color.LightGreen);
                    }
                };
                javaProcess.ErrorDataReceived += (s, args) =>
                {
                    if (!string.IsNullOrEmpty(args.Data))
                    {
                        AppendLog(args.Data, Color.LightCoral);
                    }
                };
                javaProcess.Exited += JavaProcess_Exited;

                bool started = javaProcess.Start();
                if (!started)
                {
                    throw new Exception("进程启动失败");
                }

                javaProcess.BeginOutputReadLine();
                javaProcess.BeginErrorReadLine();

                // 更新UI状态
                btnStart.Enabled = false;
                btnStop.Enabled = true;
                lblStatus.Text = "状态: 运行中";
                lblStatus.ForeColor = Color.Green;

                AppendLog("=== 服务启动成功 ===", Color.Yellow);
                AppendLog($"进程ID: {javaProcess.Id}", Color.Cyan);
                AppendLog($"工作目录: {tempDirectory}", Color.Cyan);
                AppendLog("等待服务初始化...", Color.Orange);

                statusTimer.Start();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"启动服务失败: {ex.Message}", "错误", 
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                AppendLog($"启动错误: {ex.Message}", Color.Red);
            }
        }

        private void AppendLog(string message, Color color)
        {
            if (string.IsNullOrEmpty(message))
                return;

            if (txtLog.InvokeRequired)
            {
                txtLog.Invoke(new Action(() => AppendLog(message, color)));
                return;
            }

            string timestamp = DateTime.Now.ToString("HH:mm:ss");
            string logMessage = $"[{timestamp}] {message}";

            txtLog.SelectionStart = txtLog.TextLength;
            txtLog.SelectionColor = color;
            txtLog.AppendText(logMessage + "\n");
            txtLog.ScrollToCaret();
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
            lblStatus.Text = "状态: 已停止";
            lblStatus.ForeColor = Color.Red;
            statusTimer.Stop();

            AppendLog("=== 服务已停止 ===", Color.Yellow);
            if (javaProcess != null)
            {
                AppendLog($"退出代码: {javaProcess.ExitCode}", Color.Cyan);
                javaProcess.Dispose();
                javaProcess = null;
            }
        }

        private void BtnStop_Click(object sender, EventArgs e)
        {
            StopJavaProcess();
        }

        private void StopJavaProcess()
        {
            try
            {
                if (javaProcess != null && !javaProcess.HasExited)
                {
                    AppendLog("正在停止服务...", Color.Orange);
                    
                    javaProcess.Kill();
                    
                    if (!javaProcess.WaitForExit(5000))
                    {
                        AppendLog("强制终止进程", Color.Red);
                    }
                    
                    javaProcess.Dispose();
                    javaProcess = null;
                }
            }
            catch (Exception ex)
            {
                AppendLog($"停止服务错误: {ex.Message}", Color.Red);
            }
            finally
            {
                btnStart.Enabled = true;
                btnStop.Enabled = false;
                lblStatus.Text = "状态: 已停止";
                lblStatus.ForeColor = Color.Red;
                statusTimer.Stop();
            }
        }

        private void StatusTimer_Tick(object sender, EventArgs e)
        {
            if (javaProcess != null && !javaProcess.HasExited)
            {
                try
                {
                    if (!javaProcess.HasExited)
                    {
                        lblStatus.Text = $"状态: 运行中 (PID: {javaProcess.Id})";
                        lblStatus.ForeColor = Color.Green;
                    }
                }
                catch
                {
                    // 进程可能已经结束
                }
            }
        }

        private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            StopJavaProcess();
        }
    }
}