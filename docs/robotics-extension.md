# RobotLab 实施与验证边界

本页记录原有 cell-1 双箱工位和学习实验。v0.6 新增 stack-1 布局，工位限制、轨迹和验收差异见 [多层码垛](batch-cell.md)。

## 解决什么问题

验证已经确认的小件箱位能否由固定基座六轴机械臂在指定工位完成搬运。失败时保留当前关节和货物状态，让操作者从该位置接管。教学目标是比较空间位姿示教与桌面调轴的效率。未完成真人对照前，不能对 VR 优势下结论。

| 层 | 实现与职责 |
|---|---|
| 计划 | `app/planning.py`、`app/main.py` 仍处理单层固定货道，计划格式版本固定 0.2.0。应用版本独立演进，已有 v0.1 和 v0.2 快照不重写 |
| 任务 | `app/robotics/contract.py` 从保存的箱位生成工位目标并做尺寸初筛。任务键由 64 位 plan_id、布局名、cell-1 组成 |
| 执行 | Unity 2022.3 仍从 Workbench.unity 启动。Workbench 进入 RobotLab 时停用原 Rig，返回时恢复。RobotLab 下的 Cell 持有实际仿真状态，原 Replay 仅验证输入快照 |
| 交互 | StationView 的六级 Transform 层级由关节角驱动。手柄与键鼠输入在本地转成目标位姿，FixedUpdate 每秒 30 步。网络只承担任务关联和批量记录传输 |
| 管理 | FastAPI 与 SQLite 的 robot_tasks、robot_runs 两表保存任务定义与追加式结果，Web 的 robot.html 用于查看、导出。学习实验只在编辑器和 Python 中运行 |

## 工位和单位

`unity/Assets/Resources/Cell.json` 是工位配置与合成订单来源，CellPlan.json 由相同订单的第 0 个方案派生，测试比较编号和全量快照。Web 保留原有尺寸。工作台示意图采用反向 Z 和缩尺，机器人只读取原始厘米数据。以基座地面为原点，右、上、远分别为 +X、+Y、+Z。前壁中心相对基座偏移 (0.34,0,0.30) m，Z 从前壁向尾门增大。

```text
size  = (width, height, length) / 100
local = (((lane-0.5)/lanes-0.5) * trailer.width, height/2, x+length/2) / 100
goal  = origin + local
```

每通道最多一个槽，按通道号、前壁距离排序，最多 2 箱。单箱宽 10–18 cm、长 10–20 cm、高 8–14 cm、质量不超过 3 kg，中心 X 0.18–0.50 m、Z 0.34–0.41 m，双槽中心横距至少 0.21 m。相同参数在 C# 与 Python 中有边界校验，改动需同步并升级工位版本。超范围返回 UNREACHABLE_TARGET。READY 仅表示通过工位初筛，最终执行结果由 Unity 产生。

双箱 P01、P02 的目标分别是 (0.22,0.06,0.40)、(0.46,0.06,0.40) m。标准供料 X 为 −0.46 和 −0.22 m，Z 为 0.40 m。east、west 将供料 Z 分别增减 35 mm，guard 在 (0,0.12,0.40) 加入 40×240×200 mm 实体挡板。未建模长车厢、车壁、伸缩基座或输送带。

## 运动和抓放

1. Arm 为 6R 串联机构，轴序 Y、−X、−X、−X、Y、Z。肩高 0.23 m，两杆长 0.43、0.40 m，腕至吸盘 0.12 m。角度单位 rad，逐轴限幅见 Arm.Min/Max，最大关节速度 2.5 rad/s。球腕结构允许先解腕心再分解姿态。采用单一肘型闭式逆解，正解残差回验。超出范围、奇异、换支或限位时拒绝整步，可能拒绝其他肘型可达的目标。
2. 每个候选关节步按最大 0.004 rad 间隔再采样。用扩张包围盒与线段检查连杆、底座、台面、吸盘、货箱、挡板和部分自碰撞。货物随姿态更新轴对齐包围盒，有保守误拒及离散漏检可能。未覆盖全部非相邻部件组合或真实接触动力学。
3. 只允许按顺序吸取当前箱。中心距离不超过 9 mm，竖向误差 1.5 mm 以内，角差不超过 2°。记录抓取时的相对变换，货箱保持该约束。释放要求目标距离小于 12 mm、底面高度误差小于 1.5 mm、角差小于 2°。连续 9 步检查静态约束，期间禁止运动。该判据不模拟负压、滑落、重力、材料或力矩。
4. Planner 按当前箱实时生成接近、下降、吸附、抬高、转运、放置、释放、稳定及箱间撤回目标。默认 TCP 转运高度 0.32 m，样例箱底只有 0.20 m，挡板高 0.24 m，直线转运会被挡住。停机来自碰撞检查。它是局部规划失败，存在更高路径。最后一箱放稳后停在释放位。
5. Session 在 Ready、Auto、Assist、Manual、Paused、Replay、Success、Failed 之间切换。自动与手动互斥，Take 保留整段自动前缀。手动违规拒绝该步，自动违规进入 Assist。回放使用同一 Move/Toggle，逐帧比对关节、吸盘、持箱、错误和箱体，遇到未预期偏差即失败。回放允许重现被安全拦截的指令。切换工位后拒绝不匹配的轨迹。

## HTTP 与记录

路由均在 `/api/robotics` 下，同源。计划先通过旧 POST /api/plans 确认。工位配置由版本引用，轨迹不重复携带订单。

| 请求 | 内容 |
|---|---|
| POST /sample | 用合成订单调用同一确认逻辑并返回 id |
| POST /tasks | 提交 plan_id 和 layout，返回 task_id、状态、目标和障碍 |
| GET /tasks 与 GET /tasks/{task_id} | 列表支持 plan_id、status、limit、offset，或按键读详情 |
| POST、GET /tasks/{task_id}/runs | 纯结果摘要或最近 100 次执行，含成功与失败 |
| POST、GET /tasks/{task_id}/demonstrations | 原子写入 result 和 frames，或读近 100 条带轨迹的摘要 |
| GET /demonstrations/{id} | 下载完整 JSON |

result 记录 id、plan_id、version、layout、mode、success、reason、ticks、blocks、placed、takeovers 和 path_m。mode 为 desktop、vr、auto、replay、test 或 policy。每步 tick 从零递增，时间为 tick/30 秒。q 是实测六关节角，tcp 和 command 分别为本步完成后的工具位姿和本步命令，格式 [x,y,z,qx,qy,qz,qw]。cargo 按任务顺序平铺同格式位姿，op 是 move、hold、open 或 close，owner、fault 和 held 记录控制来源、阻止原因和持箱编号。blocks 统计被拒绝的控制步，连续尝试可重复计数。暂停时间不计入 ticks。

每次最多 5400 帧、6,000,000 字节，其他 POST 限制 8192 字节。相同记录 ID 和内容重传幂等，冲突返回 409。后端独立复算正运动学、关节速度、吸盘与箱体相对变换、路径长度等。仅有摘要的 runs 无逐帧复算。客户端仍可伪造摘要，本机训练记录不具备安全审计效力。设备文件位于 persistentDataPath/robot-cell，完整 JSON 按 ID 存档，.last 指向最近成功源轨迹，.pending 用于重试。同步不更新历史方案。

## 后续试点的证据

仅可在隔离演示环境使用合成订单。真机验收要记录双眼显示、按键互斥、断连冻结、重定位、帧率和误吸情况。真人实验按相同练习次数平衡桌面先行与 VR 先行顺序。分别记录成功率、首次接管至完成的墙钟时间、被拒指令、重复调节次数与末端路程。墙钟、舒适度及重复调节次数需另行采集。工业接入还需实机参数与工具标定、载荷和动力学、独立安全联锁、认证与权限、TLS、留存策略及现场验收。当前包禁止连接真实执行器。
