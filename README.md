# 智载空间 v0.9.0

## 地轨六轴供料、双吸盘示教与整车装载

[安装与操作、验收数据和边界](docs/rail-dock.md) · [首车 133 箱](docs/rail-truck.png)

Windows 发布包解压后双击 **R6Practice.cmd** 离线试教，**Fleet500.cmd** 离线观察整车，**Dock500.cmd** 启动本地 Web 和 Unity 联调。PICO 无连接文件时进入训练工位，按 B 预约示教，按 A 运行或暂停。现有配载、Robot Lab 和龙门入口继续保留。

装载顺序仍由 Web 制定。地轨臂把符合模拟负载和尺寸的纸箱送到交接台，龙门码垛，移载机构将整托送入两列纵深托位。门洞预留量在排箱前计算。实物负载、PICO 佩戴与手柄校验单独验收。

![Unity 地轨臂带箱越过交接挡板](docs/rail-feed.png)

[开发交接与未验证项](AGENTS.md) · [PICO 真机验收记录](docs/pico-真机验收记录.md) · [装车清单与导入规则](docs/清单字段说明.md)

## 500 箱龙门码垛与整托入车

Windows 发布包双击 **Gantry500.cmd**。以 32 种尺寸、7 站合成订单完成 55 托、4 车仿真。Web 可查看单箱绕行路径和各站余载。Unity 逐步驱动龙门和托盘移载机构，按 C 切换视角，P 暂停或继续。四轴龙门用于大件，六轴关节臂保留小件接管和示教。两种工位独立。

[运行、前置条件与验收](docs/gantry.md) · [工位相机](docs/gantry.png) · [Web 路径检查](docs/gantry-web.png)

![第一车前六托装入后的相机画面](docs/gantry-truck.png)

## 批量配载与机器人连续码垛

Windows 发布包双击 **Demo100.cmd** 或 **Demo500.cmd**。浏览器查看整单，Unity 连续执行小件托盘，验收成功后换托，已完成托盘支持跳过。**Bulk.cmd** 可导入 CSV、复开订单，或选择“500 箱异规混装”查看 32 种尺寸、7 站的整单配载对比。源码运行需先构建 Windows 客户端，纯 Web 可直接运行。

[批量入门、输入模板、接口、实测及限制](docs/bulk.md) · [Web 批量工作台](http://127.0.0.1:8765/bulk.html)

![同一模拟订单按底面积优先装入 4 车，重件优先需要 5 车](docs/bulk.png)

通用托盘默认由人工交接。选择龙门并满足尺寸、吸取许可等工位约束后才可模拟入车。补料、换托和换车由模拟器完成。现场设备和 PICO 真机尚未验证。

## 单工位调试与回放

使用 `ZhiZai.exe -robot -stack` 直接进入多箱码垛。按 **AUTO** 执行六箱两列三层，等待吸盘退出再确认 **Success 6/6**。**PLAY** 重新执行记录，**SYNC** 上传完整轨迹。桌面离线双箱场景可按 **BATCH** 进入，头显离线样例可用 **SCENE** 从 WEST 切换到 STACK。

![Windows 六箱三层装载完成并回传记录](docs/stack-cell.png)

[多箱工位约束、算法与实测](docs/batch-cell.md) · [Web 工位](http://127.0.0.1:8765/robot.html)

Windows 默认仍进入配载工作台。点 **ROBOT LAB** 进入双箱单元，或用 `ZhiZai.exe -robot` 直接打开。点 **AUTO** 执行标准任务。点 **RESET → SCENE → AUTO** 在挡板前验证停机，**TAKE** 后可用六自由度手柄或键盘接管。**TEACH** 从初始位录制，放稳全部货箱后自动保存，**PLAY** 复验，**SYNC** 上传。

启动本地服务后使用机器人作业页创建任务和下载轨迹。双箱工位接受 1–2 箱，多层工位接受 3–6 个限定尺寸小件。原六箱货车和八箱大件继续用车辆工作台回放。Windows 已做脚本验证，PICO 开发包待真机测试。v0.5 学习实验独立于默认控制器。

[演示与验证步骤](docs/robotics-demo.md) · [架构、记录协议和实验边界](docs/robotics-extension.md)

![Unity Windows 实机截图，第一箱被挡板阻挡，机械臂保持抓取并等待接管](docs/robotlab.png)

桌面按 **F** 跟随吸盘，再按一次回到全景。按住鼠标右键转动视角，滚轮缩放。可从侧面观察吸盘与箱顶是否贴合、箱底能否越过挡板。

[Unity 抓取近景](docs/robotlab-detail.png) · [Blender 可编辑工位](art/ZhiZai-R6.blend) · [模型生成和验收](docs/robotics-demo.md#工位模型)

## Web 配载与逐站复核

为固定线路配送的配载员提供发车前复核。导入脱敏装车单，按站找出挡路箱，选择摆放顺序并导出装车清单。Unity 客户端可按方案编号读取 Web 已确认的箱位与试卸步骤，也可离线回放六箱样例。

[v0.2 快速演示与分工](docs/v0.2.md) · [产品需求文档](PRD.docx) · [v0.1 验收记录](docs/验收与演示.md) · [开发与协作](docs/开发与协作.md) · [持续集成](https://github.com/ggboy38/ZhiZai/actions)

![双通道装车复核](preview.png)

## 运行

Windows 解压完整发布包，安装 [uv](https://docs.astral.sh/uv/) 后双击 `start.cmd`。首次运行联网拉取 Python 3.12 与锁定依赖。已装好环境的电脑可离线演示。打开 http://127.0.0.1:8765/ ，关闭命令行窗口即可停止。若更新了代码，先运行下方同步命令。

跨平台命令行在项目根目录执行

```sh
uv sync --locked --python 3.12
uv run --locked python start.py
```

若 8765 已占用，改用 `uv run --locked uvicorn app.main:app --host 127.0.0.1 --port 8766` 并访问对应端口。接口页面为 `/docs`。

## 开始复核

1. 默认打开双通道样例。选“按站倒序”，核对挪箱、重心及各通道箱序。
2. 选择“导入与编辑”，切换六箱算例，或下载 [CSV 模板](web/route.csv)。从车厢前壁向尾门逐箱填写，通道相互独立。文件使用 UTF-8、英文逗号、固定表头，不含引号或空行。
3. 输入车厢参数，点击“检查订单并预演”。拖动旋转车厢，滚轮缩放，选择门店跳至该站第一步，前后逐步查看动作。
4. 确认方案后下载 CSV。计划保存在本机 plans.sqlite，清单首列为内容编号。清单中距离为货箱前端距前壁的距离。凭编号在 `/api/plans/{id}` 回查。

仅限本机验证。按固定通道、单层、整单装入和原位放回建模。体积利用率在同车同货的顺序对比中固定。需另行确认现场通行间隙、固定和轴荷。企业订单、数据库、账号信息和真实地址不得提交到公开仓库。
