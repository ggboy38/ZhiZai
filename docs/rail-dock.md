# 智载空间 v0.9.0 操作与验收

## 先跑一次

Windows 发布包解压到可写目录，保留 Windows 子目录。R6Practice.cmd 直接运行 32 箱训练单，Fleet500.cmd 运行 500 箱整单，均无需联网。Dock500.cmd 用本地 Web 生成并确认新单，再启动同一编号的 Unity 作业。Web 联调需要 Python 3.12 与锁定依赖，首次用 uv sync --locked --python 3.12 安装。只启动工作台可执行 Bulk.cmd --dock，确认后将编号贴回终端。原 Gantry500.cmd 仍运行独立龙门流程。

PICO Neo 3 安装开发包后，唤醒双手柄，完成头显系统提示，在应用库中打开 ZhiZai。没有连接文件时默认进入暂停的训练工位。站在留有活动空间的位置，面朝正前方。打开后未检测到跟踪时保持暂停。先松开右手握把、扳机和 A/B。

| 操作 | PICO | Windows |
|---|---|---|
| 开始或暂停 | 右手 A | P |
| 预约下一只合格箱的示教 | 右手 B，自动推进至示教点 | T |
| 移动和旋转腕部 | 按住右手握把，松开后重新定位 | A/D、W/S 平移，Q/E 改抬升高度 |
| 调节吸盘中心距 | 右摇杆左右 | 左右方括号 |
| 试抓并验证 | 保持握把按下，扣右扳机 | Enter |
| 观察上料、码垛与整车 | 左手 X 逐次切换 | C 逐次切换，右键旋转、滚轮变焦 |
| 调速 | 左摇杆按下 | SPEED |
| 返回工作台 | 左手 Y | Esc |

训练时先按 B，等到 ALIGNING 结束。把两个吸盘对准箱顶封胶带两侧，腕部保持接近竖直。初次建议间距 96 至 110 mm，抬升 90 mm，沿胶带平移几毫米，保持横向偏移接近 0。触发试抓后先做完整路径预检。到交接台释放并退回后，才会保存本机最近一份模板。再次按 B 可以回正，回正后再按一次可以退出示教，继续自动供料。跟踪丢失或应用切到后台时暂停。恢复跟踪后先松开按键，再按 A。Y 返回后选择 FLEET 500 可看混合整单。X 切换到车厢观察位时显示计划卸货站次和该站卸后余箱。

![地轨抓取](rail-feed.png)

## 连接 Web 订单

1. 电脑运行 Bulk.cmd --dock，在浏览器选择龙门样例或导入规则纸箱，确认方案，下载 PICO 连接文件。让服务保持运行。一个编号只使用一个执行端，避免桌面和头显同时执行。
2. 使用 USB 连接且确认开发调试。在连接文件所在目录执行下面的 PowerShell。命令针对本机回环地址，使用文件中的实际端口。若之前已有 zhizai-link.json，先备份。PICO 首次进入应用后才有持久化目录。
3. 重新启动应用。联机按托上传原 portal-1 轴编码回执，断线按 A 重试。更换启动端口后重新下载并转发。离线时可在应用关闭后把连接文件重命名为 zhizai-link.json.bak。

```powershell
$link = Get-Content -Raw ./zhizai-link.json | ConvertFrom-Json
$uri = [uri]$link.url
if (!$uri.IsLoopback -or $link.mode -ne 'dock' -or $link.id -notmatch '^[a-f0-9]{64}$') { throw 'Invalid dock link' }
$port = $uri.Port
adb reverse "tcp:$port" "tcp:$port"
adb push ./zhizai-link.json /sdcard/Android/data/com.zhizai.rehearsal/files/zhizai-link.json
```

## 执行范围

- 配载程序在重件、底面、承载优先方案之间择优，沿用载重、站序、支撑、卸后重心与箱位校验。含板高度上限取托盘上限、1600 mm、车内高度与门洞净高较小值减 30 mm 三者的最小值。预留只扣一次，单箱加托板仍超高时列入未装清单。
- 新工位使用独立的双吸盘仿真配置。上料时箱长 160 至 550 mm、宽 160 至 480 mm、高 80 至 340 mm、质量不超过 6 kg，须已通过龙门吸取许可检查。6 kg 是新工位的仿真假设，不能当作原 R6 的实测额定负载。其他合格箱沿用原供料台。供料、补托与换车仍是仿真输入。
- 地轨实际移动 1220 mm。按每个控制步同步求解滑台、六轴、146 mm 工具工作点与刚性载荷。抓放各停留 9 步。放下并退让前龙门不能开始抓取。检查简化连杆、立柱、吸盘横梁、挡板、桌面、在托货物、移载车道和门框。碰撞时保留上一个有效状态，不继续报完成。几何检查不模拟真空泄漏、软纸板变形、动态人员或现场安全联锁。
- 示教保存箱面归一化偏移、抬升、吸盘间距、箱规、重量和来源。姿态用于引导，实际封合时保持竖直。直径 38 mm 的两个吸盘分别检查封缝与外缘，允许中心距 64 至 116 mm，但过窄或偏移过大的抓位会被拒绝。新箱单边尺寸差不超过 100 mm、质量差不超过 750 g 时才可能复用。还须通过双点接触、逆解、限速、碰撞、释放及退出复验。失败的候选回到默认策略。记录在 Application.persistentDataPath 下的 r6-dual-infeed-1.json。现阶段为单模板，本机保存，不跨设备自动同步。
- 车厢内采用两列整托纵深移载。短臂只负责供料，龙门负责逐箱码垛。现场需另行确认车辆与纵深移载机构适配、承重、端部退让和固定方式。整车仿真并不证明六轴臂能在车内任意位置逐箱堆放。Web 回执校验覆盖原龙门与整托移载编码，新增上料臂在 Unity 内独立检查。离线订单不上传。

![首车 133 箱、14 托](rail-truck.png)

## 测试记录

Windows 使用 Unity 2022.3.62f1。PICO 使用 Unity 2022.3.62f1c1 与同版本的 Android ARM64 开发运行库、PICO Integration 2.5.3。已导入四个模型文件，运行时取用地轨、双吸盘腕部与关节、滚门及托盘网格，按实时数据生成箱位。车厢采用敞视显示。PICO 打包脚本仅在暂存工程隔离缺失 CLIB 的可选在线服务目录。

| 检查 | 结果 |
|---|---|
| Python、浏览器 | 112 个测试通过。浏览器核对 PICO 链接与整单编号、路径预览、封路拒绝和计划保存 |
| 训练 32 箱 | 8 托，32 次地轨供料。脚本构造的示教参数复验通过 23 次 |
| 整单 500 箱，种子 17 | 55 托、4 车，65 次地轨供料，435 次原台供料。脚本模板复用 49 次，龙门及移载合计 175943 步 |
| Windows 联机 | 标准门高、1500 mm 与 1530 mm 三种条件均验收 500 箱，复开均无重复执行。1500 mm 工况下 T009 由 1500 mm 改排至 1160 mm |
| 纵深 | 厢内长 9200 mm，最远移载 9380 mm，含车尾前的 400 mm 工位距离。首车两列七排、14 托、133 箱 |
| 负例与旧版 | 封缝、超重、人工示教提前保存、持箱碰撞、门高不足、封路、首尾交接时序和旧版回放检查通过 |
| PICO Neo 3 | 首次启动发现资源和 Android 运行库版本冲突。匹配版已安装并核对摘要，真机启动进入 32 箱训练单，检测到头显及右手柄跟踪和按键接口，休眠后应用暂停。双眼显示、按键实际触发、真人示教、失跟恢复、USB 联机和帧率待佩戴验证 |

本次 APK 的 SHA-256 为 `794b55ca81515a1e57855ea505d3fabf654d38ab4a24f5832c40b7a6f4281241`。同版本号的早期包不能用于此次验证。在 USB 调试已授权的电脑上，使用 PowerShell 7 运行 `./checks/start-pico.ps1`。脚本等待头显回到主页后启动应用，最长等待 120 秒，打印跟踪状态和 A 键启动事件。检测到 DOCK_RUN 才返回成功。

本轮 Neo 3 的 Unity 日志节选如下。启动阶段短暂等待头部跟踪，约 249 ms 后读取成功。最后一条记录为暂停，本轮没有记录到 DOCK_RUN，不能据此认定已完成真人抓放。

```text
16:39:26.457  DOCK_READY xr=True head=PICO HMD count=32 strategy=承载优先
16:39:26.498  INDUSTRIAL_READY: 10 component meshes
16:39:26.505  DOCK_TRACKING_WAIT HEAD TRACKING LOST
16:39:26.754  DOCK_TRACKING_READY head and right grip/trigger/A/B
16:39:27.409  onPause
```

合成订单、脚本操作不计入真人示教。现场节拍、实际抓取成功率和生产效益尚无数据。

## 源码复测

仓库根目录执行。Unity 菜单 ZhiZai → Check Offline Replay 同时校验新旧工位。通过 Build Windows 构建后运行命令。使用 checks/prepare-pico.ps1 按 v0.2 指南准备 PICO 暂存工程。

```powershell
uv run --locked pytest -q
uv run --locked python -m checks.dock_sample
uv run --locked python -m checks.bulk_smoke unity/dist/Windows/ZhiZai.exe --dock --count 500 --seed 17
uv run --locked python -m checks.bulk_smoke unity/dist/Windows/ZhiZai.exe --dock --count 500 --seed 17 --door-height 1500
uv run --locked python -m checks.bulk_smoke unity/dist/Windows/ZhiZai.exe --dock --count 500 --seed 17 --photo local-data/dock09
```

首车完整画面由带图形设备的 Unity 编辑器执行 DockCheck.FirstTruck，生成 dist/FirstTruck.png。全部托位由逐步运行得到。
