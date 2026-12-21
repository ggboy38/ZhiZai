# 智载空间 v0.6.0

[开发交接与未验证项](AGENTS.md) · [PICO 真机验收记录](docs/pico-真机验收记录.md) · [装车清单与导入规则](docs/清单字段说明.md)

## 机器人装载仿真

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
