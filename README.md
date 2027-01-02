# 智载 · VR 机械臂示教工作站 v2 试点

单工位仿真采集、质检与交付。机械臂使用六轴正逆解、限位、关节插值、碰撞检查和刚性抓取。不会连接实体机器人。旧装箱项目保存在 Git 标签 `legacy-loading-67e7e16`。

## 直接体验

1. 在新版目录双击 `start.cmd`，打开 [本机工作台](http://127.0.0.1:8765/)。首次安装需要 Python 3.12 和 uv。默认数据库为 `local-data/studio/studio.sqlite`，不读旧订单。浏览器只访问本机。
2. 在「采集记录」选失败纠正。点 3.00 秒的吸取事件，看第 90 步倾斜拒抓，再看第 100 步成功。两路视频展示动作前状态，文字显示动作后结果。拖动进度条，展开三维姿态复查，旋转查看工件和挡板。这里是脚本样例。
3. 在「发布任务」选择取放、定向、绕障或纠错。定向任务设 5° 至 40° 或相同范围的负角度。其他任务用 0°。每次发布生成新快照。首版工件按任务固定，支持改变来料 X 和 Z。
4. 启动 `unity/dist/Windows/ZhiZai.exe` 或安装 PICO 版。使用 FETCH 获取最新任务。TASK 在四类内置样例间切换。PRACTICE 允许近距离自动微调，RECORD 开启正式手动采集。
5. 完成后自动保存。断网显示 LOCAL，恢复连接后选 SYNC 重传。PLAY 只读查看最近一条，RESET 回到起点。STOP 中止或 FAIL 标失败均需在三秒内再次按同一按钮确认。
6. 回到 Web 刷新，点击「生成画面」，完成后逐条审核。缺失追踪、未生成画面及中止记录不能直接通过。区间以 0 为起点、结束步不含在内，整条通过才可进入正式导出。展开审核历史可按区间跳回原画面。界面统计审核通过数量，最终交付数以双格式校验结果为准。
7. 「批量导出」选择人工成功、纠正、失败或脚本验证。后台任务通过官方加载和逐步数值校验后提供 ZIP。脚本、桌面、练习和回放不计入人工数量。

## PICO Neo 3

使用可调试的头显、USB 数据线及 adb。新版包名 `com.zhizai.studio`。保留旧版装箱应用。下列指令在新版根目录运行，按实际文件位置指定 APK。

```powershell
adb devices
adb install -r ..\交付\智载示教工作站-v2试点\ZhiZai-Studio.apk
pwsh -File ./checks/connect-pico.ps1 -OperatorId operator01
```

先启动电脑端服务并关闭头显应用，再运行上述命令。脚本配置 USB 反向端口、写入操作者代号并读回核对。换人时更换代号重新运行脚本。每次拔线重连需要恢复端口。脚本通过后，在头显打开 ZhiZai Studio。首次使用先松开握持与扳机，右手射线点按钮。握住右侧握键控制末端，移动手柄控制位置，转腕调整姿态。松开可换手位，工件保持吸附。左手握住进入 0.1 倍精调。握持时扣右扳机一次抓取，松键再握后移动，再扣一次释放。对准时注意 XYZ 偏差及角度。拒抓或碰撞后松开按钮并重新握持。追踪恢复后松键，点 PAUSE 继续，再握持。长按扳机不重复触发。取放区域和手柄反馈须在真机确认。

正式采集需使用独立操作者代号，默认 local 的记录会保留并标记 UNASSIGNED_OPERATOR，不能审核通过。手工配置时，在应用的 files/studio/settings.json 写入以下内容并重启。probeViews 可设为 0、1、2，默认关闭。非零时额外记录低分辨率的实时性能探针，约每秒五次，文件只在设备的 .probe 目录。同步读回可能造成卡顿，仅作性能实验，不作为训练相机数据。

```json
{"endpoint":"http://127.0.0.1:8765","operator_id":"operator01","probeViews":0}
```

桌面键盘 F 取任务，T 切换，R 正式采集，WASD 水平，E/Q 上下，I/K、L/J、O/U 旋转，左 Shift 微调，空格切换吸取释放，P 暂停，Esc 两次中止，B 回放。桌面记录不能证明头显体验。

## 构建与重放

- Windows 工程 `unity` 用 Unity 2022.3.62f1。执行编辑器菜单 ZhiZai / Build Windows，或批处理 `-executeMethod ZhiZaiBuild.Windows`。构建前会跑四类任务及逐步回放。
- Android 使用独立暂存工程。PowerShell 7 调用 `./checks/prepare-pico.ps1 -SourceXRProject <已配置PICO的工程> -TargetProject <新的暂存目录>`。在暂存工程使用匹配 Android ARM64 运行库的 Unity 2022.3.62f1c1，执行 `-buildTarget Android -executeMethod ZhiZaiBuild.CoursePico`。SDK 和 Loader 需自行配置，仓库不含第三方 SDK。
- Blender 5.2.2 后台执行 `blender --background --factory-startup --python-exit-code 1 --python tools/blender_cell.py`。更新 Industrial.bytes 后复测模型，并核对 local-data/industrial 下的源文件与 art 内的发布源一致。
- 干净工程无本机示教数据。可在 Windows 版构建后运行以下命令生成脚本验证集。需要可用的图形设备、FFmpeg 和 H.264 编码器。

```powershell
$here = (Get-Location).Path
$env:UV_PROJECT_ENVIRONMENT = '.studio-env'
uv sync --locked
Start-Process -WindowStyle Hidden -Wait -FilePath .\unity\dist\Windows\ZhiZai.exe -ArgumentList "-batchmode -fixtures `"$here\local-data\studio\samples`""
uv run --locked python -m app.media --import-dir local-data/studio/samples
uv run --locked pytest -q
```

[接口说明](http://127.0.0.1:8765/docs) · [采集与验收记录](docs/验收.md) · [导出与复查](docs/数据交付.md)

本版适用于受控的本机试点。没有多人登录和权限隔离。禁止将服务转发到公共网络。项目使用去标识化编号。运行数据与本地导出包不进入 Git。
