# PICO Neo3 真机验收记录

用于 #2 与 #6 的证据归档。记录在设备上实测后填写，保存为 JSON，用脚本校验后随 PR 提交。

## 步骤

1. 在电脑上对实际安装的 APK 计算摘要，并用同一个文件执行 `adb install -r`。记录摘要时使用小写。下方命令假定在仓库根目录，APK 位于同级交付目录。
2. 记录设备型号与系统版本（设置 → 关于本机）。
3. 连续使用不少于 5 分钟，逐项记录下表检查结果。
4. 录屏或拍照作为附件，未通过的检查项必须写明现象与复现步骤。
5. 运行校验脚本。即使发生失败也保留记录和复现材料，去除敏感信息后归档。校验程序不会操作设备或判断录屏内容。

```powershell
$apk = "../交付/ZhiZai-v0.4.1-PICO-dev.apk"
(Get-FileHash -LiteralPath $apk -Algorithm SHA256).Hash.ToLowerInvariant()
adb install -r $apk
New-Item -ItemType Directory -Force local-data | Out-Null
if (!(Test-Path local-data/pico-record.json)) {
    uv run --locked python -m checks.pico_record --template --apk $apk | Set-Content -Encoding utf8 local-data/pico-record.json
}
# 实测后填写记录，再执行校验
uv run --locked python -m checks.pico_record local-data/pico-record.json --apk $apk
```

上方命令保留已有文件。也可将下方模板另存为 `local-data/pico-record.json`。实测后逐项将 null 改为 true 或 false。系统版本填三段数字，额外的固件构建号写入 notes。没有本地安装包时可省略 `--apk` 及路径，该模式只检查记录。

| 退出码 | 含义 |
|---|---|
| 0 | 格式有效，全部标记通过，仍需核对录屏与设备 |
| 1 | 记录不完整、取值错误或 APK 摘要不一致 |
| 2 | 命令、文件读取、JSON 语法或重复字段错误 |
| 3 | 记录有效，有检查项未通过 |

## 检查项

| 键 | 内容 |
|---|---|
| binocular_display | 双眼画面是否正常、有无重影 |
| head_tracking | 头部跟踪 |
| ray_hit | 右手射线与按钮命中 |
| trigger | 扳机执行 |
| next | Next 逐箱 |
| next_stop | Next Stop 跳站 |
| reset | Reset |
| reload | Reload |
| offline_recovery | 断网恢复 |
| tracking_loss_pause | 丢失跟踪后暂停 |
| re_enable | 恢复后重新使能 |
| trigger_exclusive | 自动与手动扳机互斥 |
| two_parcel_place | 两箱放置 |

## 记录模板

```json
{
  "device_model": "PICO Neo3",
  "system_version": "",
  "apk_sha256": "",
  "tester": "",
  "date": "",
  "minutes": null,
  "checks": {
    "binocular_display": {"pass": null},
    "head_tracking": {"pass": null},
    "ray_hit": {"pass": null},
    "trigger": {"pass": null},
    "next": {"pass": null},
    "next_stop": {"pass": null},
    "reset": {"pass": null},
    "reload": {"pass": null},
    "offline_recovery": {"pass": null},
    "tracking_loss_pause": {"pass": null},
    "re_enable": {"pass": null},
    "trigger_exclusive": {"pass": null},
    "two_parcel_place": {"pass": null}
  },
  "notes": ""
}
```

未通过的项写成 `{"pass": false, "evidence": "现象、复现步骤与附件名"}`。
