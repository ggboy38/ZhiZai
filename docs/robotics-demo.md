# 双箱工位操作与验收

本页保留双箱基准流程。v0.6 的 3–6 箱多层任务见 [多箱工位](batch-cell.md)。

## 最短路径

1. 解压 Windows 包，保留同级 DLL 和数据目录。双击 ZhiZai.exe 后点 ROBOT LAB，或执行 `.\ZhiZai.exe -robot`。不填方案编号时，自动载入合成双箱。单击 AUTO，观察吸盘逐箱搬运，完成后应显示 Success 2/2。PLAY 会重置并按原指令复验。
2. RESET 后用 SCENE 切到 GUARD，按 AUTO。约 6.9 秒模拟时间后，第一箱碰撞候选被拒绝，状态为 Assist / PAYLOAD_BARRIER。按 TAKE 接管，按 E 抬升至箱底明显高过挡板。样例可把 TCP 从 320 提至约 410 mm，此时面板 Y 目标差约 −290 mm。D 平移至 X 差接近零，Q 下降到对位区，空格释放。待稳定后再抬升、移到第二箱正上方、下降、吸取、抬过挡板、送达第二槽并释放。PLAY 检查同一条含接管片段的记录。
3. 若要全程人工示教，在 Ready 时选 TEACH。屏幕的 XYZ 为当前吸盘到吸取点或放置点的差值，单位 mm。目标点以绿色小球显示。先水平对位再下降，保持工具竖直。接近目标 25 mm、12° 内按抓放键可启动低速对齐，实际吸取仍需满足严格接触阈值。不可直接在远处按键取箱。
4. PAUSE 切换暂停和恢复，STOP 中断本轮并留存失败记录。任务放稳后自动结束，RESET 重新初始化，BACK 返回旧工作台。SCENE 按 plain、guard、east、west 顺序切换。测试期间切换场景前先结束当前操作。

## 工位模型

桌面按 **F** 在全景与吸盘跟随之间切换，按住鼠标右键旋转，滚轮缩放。遇到 GUARD 停机时切换近景，从侧面看 P01 箱底和挡板顶缘。接管抬升，待箱底高于挡板后再横移。跟随视角只调整桌面相机。头显仍由佩戴者控制视角。黄灯表示暂停或等待接管，红灯表示失败或输入无效，其他状态显示绿灯。具体原因以面板文字为准。

![Unity 挡板场景近景，第一箱等待接管](robotlab-detail.png)

使用 Blender 5.2.2 LTS 打开 [ZhiZai-R6.blend](../art/ZhiZai-R6.blend)，按 F12 渲染示意姿态。场景内的示意货箱、屏幕文字和目标框只用于构图。Unity 使用运行时货单、状态和轨迹。Cycles 的凹凸材质、反射与布光只用于离线渲染。

从仓库根目录执行下列命令可重新生成模型。生成器以脚本参数为准，覆盖运行时网格与 local-data 下的同名产物。直接在 .blend 里调整造型不会自动同步到 Unity。要长期保留改动，需同步修改生成脚本，并在核验后更新 art 中的源文件。

```powershell
blender --background --factory-startup --python-exit-code 1 --python tools/blender_cell.py -- --render-still
uv run --locked pytest -q tests/test_industrial.py
```

省略 `-- --render-still` 可跳过静帧渲染。导出物为 `local-data/industrial/ZhiZai-R6.blend`、可选的 `Station.png` 和 `unity/Assets/Resources/Industrial.bytes`。脚本用毫米建模，输出米制局部坐标，交换 Y/Z 后反转三角形顶点顺序。10 组网格合计 68,685 个三角形，含一份可复用的货箱网格。六个关节分别沿用 Arm.Link 和 Arm.Turn，吸盘下缘距腕心 120 mm。装饰外壳不参与求解。碰撞仍使用 Cell 的简化几何，不能据此推断真实设备的安全间隙。

若看到空壳或模型缺失，先核对生成日志的 CELL_MESH 与两项网格测试，再用 Unity 重新构建。若面板文字缺失，确认 CellLegend.shader 随工程导入。PICO 真机复核需分别观察左右眼文字、手柄射线落点、抓取接触与帧率。

## 联机与断网

在源码根目录启动本机服务。首次安装需 Python 3.12 和 uv。

```powershell
uv sync --locked
uv run --locked uvicorn app.main:app --host 127.0.0.1 --port 8765
```

- 打开 http://127.0.0.1:8765/robot.html ，选择工位，点“使用双箱样例”。也可从配载首页确认清单，再点“生成机器人任务”。原六箱和八箱属于超范围验收用例，应返回 UNREACHABLE_TARGET。
- 复制完整编号到 Windows 旧工作台第二个输入框，填写服务根地址，点击 ROBOT LAB。选择与 Web 相同的场景。先前已读取的计划可从设备缓存打开。新编号必须先读取到对应快照。
- 执行完成后点 SYNC。上传范围为当前方案及当前场景的待传文件。断网时记录留在本机，恢复同一服务后再按 SYNC。Web 点“刷新记录”查看状态、步数折算时间、阻止指令、接管、路径和 JSON。回放只上传摘要。PLAY 使用本机该场景最后一次成功的非回放轨迹，Web 下载仅用于分析。
- PICO 安装开发包后默认进入原工作台，射线点 ROBOT LAB。离线不需要网络。局域网连接文件和 SDK 准备方式见 [v0.2 指南](v0.2.md)，保持包名 com.zhizai.rehearsal。只在隔离测试网使用合成数据。Android 开发包允许明文测试连接。
- 右手松开握把时用扳机点击面板，按住握把建立相对位姿控制，位移比例 1:1，旋转使用手柄相对四元数。握把按住时扳机执行吸取或释放，微调完成前保持握把。松开保持不动，下一次重新定位。跟踪丢失后需恢复跟踪，松开握把，点击 PAUSE 恢复，再重新按住握把。实际按键映射、舒适度和跟踪可靠性待 PICO 真机验收。

## 可复现回归

```powershell
uv run --locked pytest -q
uv run --locked ruff check app tests learning checks tools/blender_cell.py start.py
node --check web/robot.js
uv run --locked --with playwright==1.56.0 python -m playwright install chromium
uv run --locked --with playwright==1.56.0 python checks/browser_smoke.py
```

从 Unity 2022.3.62f1c1 打开 unity 工程，菜单 ZhiZai → Check Offline Replay 同时验证两种模式。Build Windows 后执行以下命令。也可用编辑器的 -batchmode -nographics -quit -projectPath 指向 unity 绝对路径，配合 -executeMethod ZhiZaiBuild.Windows 构建。在非交互式环境省略截图参数。

```powershell
New-Item -ItemType Directory -Force local-data
uv run --locked python -m checks.unity_smoke unity/dist/Windows/ZhiZai.exe --log local-data/replay.log
uv run --locked python -m checks.unity_smoke unity/dist/Windows/ZhiZai.exe --robot --log local-data/robot.log
uv run --locked python -m checks.unity_smoke unity/dist/Windows/ZhiZai.exe --robot --tool-view --log local-data/detail.log --screenshot local-data/detail.png
```

Windows 脚本使用临时数据库和本机随机端口。标准双箱的测试输入、自动、回放均为 639 步、阻止 0 次。挡板接管测试和回放均为 825 步，拦截 1 次，源轨迹接管 1 次。来源 test 是脚本控制，未计入真人表现。旧回放仍在第二站暂移和恢复 F。PICO 开发 APK 已核对 ARM64、XR Platform 2.5.3、原生库、XR 子系统、清单和签名，未在设备上执行。

## v0.5 实验

使用编辑器批处理调用 RobotExperiment.Collect，写入 local-data/bc 的四份固定场景轨迹，再在项目根目录执行下方独立脚本，最后调用 RobotExperiment.Evaluate。Collect 会重新生成 plain.json、guard.json、east.json、west.json。保留额外真人样本时，按布局命名为 plain-001.json 或 guard-001.json 等，使用同一内置双箱订单与工位版本。训练依赖只供实验使用。

```powershell
$editor = (Resolve-Path ../Builds/Unity2022.3.62f1c1/Editor/Unity.exe).Path
$project = (Resolve-Path unity).Path
$opts = "-batchmode -nographics -quit -projectPath `"$project`" -executeMethod"
Start-Process -FilePath $editor -ArgumentList "$opts RobotExperiment.Collect -logFile `"$project/../local-data/collect.log`"" -Wait -WindowStyle Hidden
uv run --no-project --python 3.12 --with-requirements learning/requirements.txt python learning/train.py
Start-Process -FilePath $editor -ArgumentList "$opts RobotExperiment.Evaluate -logFile `"$project/../local-data/evaluate.log`"" -Wait -WindowStyle Hidden
Select-String local-data/evaluate.log -Pattern BC_TEST
```

本次在本机 Python 3.12、PyTorch 2.11.0 CPU 执行，种子 38。plain 自动和 guard 模拟接管两条合成轨迹用于训练，共 1429 个相邻动作样本。east 一条验证轨迹提供 621 个动作样本。west 的供料 Z 比标准位置少 35 mm，只用于闭环测试。输入使用前一帧的关节、工具位姿、抓放目标、持箱和挡板状态。MLP 输出平移、旋转增量和抓放类别，推理仍走 Unity 关节与碰撞约束。无模型文件随客户端发布。

| 留出场景 west | 结果 |
|---|---|
| 确定性规划 | 两箱完成，640 步 |
| plain 原轨迹复用 | 布局不符，被 WRONG_CLIP 拒绝，未执行 |
| 行为克隆 | 第 106 步触发 ALIGN_CUP，放置 0 箱，停止评估 |

验证损失约 0.017384 仅用于选取模型。单个测试场景和两条合成训练轨迹无法评价泛化成功率。真人样本数为 0。下轮优先采集独立真人示教、记录失败恢复和同一参与者桌面及 VR 的平衡顺序对照。
