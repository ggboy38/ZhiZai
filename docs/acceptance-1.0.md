# v1.0 验收记录与真机测试表

软件回归通过。ADB 检查时无已连接设备，未安装或佩戴测试本版 APK。所有 PICO 体验指标待实测。旧版录屏只能证明当时的交互，不能代替当前版本的验收。

## 已执行的检查

|范围|输入与观测|结果|
|---|---|---|
|Python 与静态检查|Python 3.12，pytest，Ruff|124 项通过，TestClient 有一条依赖弃用警告，Ruff 通过|
|浏览器|checks/browser_smoke.py，真实浏览器与临时库|运行完成，整托、直装与进度接口返回成功|
|Windows|Unity 2022.3.62f1，Windows x64|构建通过，三箱实操与直装入口启动完成|
|Android|Unity 2022.3.62f1c1，ARM64，1.0.0|两套构建都执行编辑器回归，APK 结构和 v2 签名验证通过|
|沙盘|32 箱训练单 T001、T002 换位|最大横偏 349.562 → 147.447 毫米，仅此样单|
|批量装车|500 箱，Windows 主流程与修订流程|两次均返回 55 托、4 车，R6 供料检查通过|
|异常|32 箱常规、占位挡板与低门|常规 0 次绕行，受阻 9 次绕行，低门拒绝派发|
|独立直装|三站满位单，后端重算|180 箱、4 列、15 排、3 层，1,035 千克，剩余 0 箱|
|手动示教|Unity 模拟手柄位姿，来源 desktop|首箱持箱轨迹 796 点，错误吸合与提前释放各被拒绝一次，随后两箱分别放行|
|复用边界|重量差过大、门区受阻|复验拒绝，无条件直接放行不可用|

首次回归发现手动放箱后可能在退臂前进入下一箱的等待状态。修正为本箱确认后走完退出段，再让下一箱独立等待放行。回归同时检查了首箱禁自动、重教、同规格与跨规格复验。构建期间的 Unity 检查运行在编辑器环境中。

三箱复用修复增加偏宽转弯回归。首箱由模拟手柄示教，保持同尺寸叠放和跨规格确认步骤。第三箱的整段原轨迹映射受阻时，复核吸附点并重新规划进车与退臂，等操作员放行后才搬运。另检查宽封带间距重算、偏重箱抓点不匹配、超重差和低门拒绝。

### 复现入口

在源码根目录准备 Python 3.12 和 uv。浏览器测试需安装 Chromium 或配置 CHROMIUM_EXE。Windows 联调测试需要先将交付包的 Windows 目录放到源码根目录或向测试指定可执行文件路径。

~~~powershell
uv sync --locked --python 3.12
uv run --locked pytest -q
uv run --locked ruff check
uv run --locked --with playwright==1.56.0 python checks/browser_smoke.py
uv run --locked python -m checks.bulk_smoke Windows/ZhiZai.exe --count 500 --dock --feed-lane 2 --revise
uv run --locked python -m checks.direct_smoke 路径/direct-180.json
uv run --locked python -m checks.pico_apk 路径/ZhiZai-v1.0.0-PICO.apk
~~~

Unity 回归入口见 Assets/Editor/DockCheck.cs。构建入口为 ZhiZaiBuild.Windows 与 ZhiZaiBuild.CoursePico。运行训练时查看 Unity 持久化目录中本次会话的 lesson 文件。首箱 K07-0029 为 490 × 380 × 190 毫米、6 千克，第二箱 K07-0086 同规格，第三箱 K10-0054 为 550 × 320 × 340 毫米、5.5 千克。模拟耗时不代表操作员用时。

## PICO Neo 3 现场记录表

测试前记录日期、匿名操作者编号、系统版本、APK 摘要、电量、刷新率和环境温度。建议至少两位操作者各做五轮，第一轮单独统计。记录每次开始与中止，避免只计算成功保存的箱子。

|项目|操作与判定|本版实测|
|---|---|---|
|佩戴与导航|校准高低远近，读出箱号和当前步骤，在各工位切换并返回|待测|
|完整三箱|首箱手动吸合、抬起、换握、落箱，后两箱检查复验并放行。记录首抓成功数、完成轮数和总尝试数|待测|
|错误操作|未贴合时扣扳机，持箱偏离落点时请求释放，观察是否拒绝且保留货箱|待测|
|断控|空手和持箱时分别短暂遮挡手柄，再恢复跟踪。记录停顿、恢复时间、跳变或误触发|待测|
|联机与恢复|Pico500 联机核对同一订单，直装回执阶段中断连接再恢复，检查重试与重复计数|待测|
|持续负载|连续操作至少 15 分钟，记录窗口帧率、内存、系统温控状态和主观不适|待测|

测试时从新终端开始一次独立采集，完成后按 Ctrl+C。保留本轮原始日志，以下命令无需清空设备历史日志。

~~~powershell
adb logcat -T 1 -s Unity:I > pico-run.log
python -X utf8 -m checks.pico_session pico-run.log > pico-summary.json
adb shell dumpsys thermalservice
~~~

只在直装界面且跟踪就绪时约每 10 秒生成一条 VR_SAMPLE。最低值是采样窗口平均帧率的最低值，内存为 Unity 已分配量，均不等于系统峰值。DOCK_INPUT_GAP 与 DOCK_REACQUIRED 分别表示输入中断和重新获取。日志工具不推断未完成次数，不将桌面练习计入 VR。温控数据以系统可提供的信息为准。若没有有效样本，结果应标为未测。
