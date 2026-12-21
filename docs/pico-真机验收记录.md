# PICO Neo3 真机验收记录

用于 #2 与 #6 的证据归档。记录在设备上实测后填写，保存为 JSON，用脚本校验后随 PR 提交。

## 步骤

1. 安装开发 APK：`adb install -r ZhiZai.apk`，用 `adb shell sha256sum` 记录安装包摘要。
2. 记录设备型号与系统版本（设置 → 关于本机）。
3. 连续使用不少于 5 分钟，逐项记录下表检查结果。
4. 录屏或拍照作为附件，未通过的检查项必须写明现象与复现步骤。
5. 运行校验脚本，通过后提交。

```sh
uv run --locked python -m checks.pico_record docs/pico-record-<日期>.json
```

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
  "system_version": "5.4.0",
  "apk_sha256": "填写 64 位小写十六进制",
  "tester": "填写 GitHub 账号",
  "date": "2026-12-21",
  "minutes": 5,
  "checks": {
    "binocular_display": {"pass": true},
    "head_tracking": {"pass": true},
    "ray_hit": {"pass": true},
    "trigger": {"pass": true},
    "next": {"pass": true},
    "next_stop": {"pass": true},
    "reset": {"pass": true},
    "reload": {"pass": true},
    "offline_recovery": {"pass": true},
    "tracking_loss_pause": {"pass": true},
    "re_enable": {"pass": true},
    "trigger_exclusive": {"pass": true},
    "two_parcel_place": {"pass": true}
  },
  "notes": ""
}
```

未通过的项写成 `{"pass": false, "evidence": "现象、复现步骤与附件名"}`。
