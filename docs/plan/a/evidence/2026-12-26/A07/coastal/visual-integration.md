# 画面和接入建议

- 在 HarborVoyage 恢复时用已核验的船只天气模型、种子和 tick 创建时钟。旧世界缺字段用 Legacy。新世界明确设为 Coastal。旧存档的备份、迁移、读写与同版本冲突不得改写模型。若另有模拟烹饪或天气的入口，一律消费同一时刻的 frame，不再单独创建一套天气。
- WeatherKind.Cloudy 和 WeatherKind.Fog 追加双语名称“多云 / Cloudy”“浓雾 / Fog”。种子 68 的 tick 6000、24000 可检查稳定晴云和浓雾。HUD 的能见距离读取 frame.Visibility，保留米制单位；日照、航向、风吹向分别显示。
- HarborAtmosphere 继续用 frame.Daylight 控制昼夜、frame.Rain 控制雨滴开关和落雨、frame.Visibility 控制雾密度。用于灯光遮蔽、颜色和天空 _Weather.y 的混合因子可改用 frame.CloudCover；旧版的该字段保留原 Rain，避免旧画面突变。不要把 CloudCover 当降水，不修改音效与火熄灭条件。雾的灰白色应随昼夜变暗。种子 68 的稳定浓雾发生在当地 17.6 时，太阳尚未落下，天空不可直接切为夜色。
- HarborWater.UpdateSurface 的远海基准由 (float)SeaSampler.MeanLevel 改为 (float)(SeaSampler.MeanLevel + frame.Tide)。保留近处 sea.Sample(x,z,frame) 和原有插值即可。近处 API 已包含潮位，重复传 tide 会导致数值翻倍。海面缓存和天空缓存的刷新键建议包含 Model、Seed、Tick。
- 当前 HarborWater.shader 的远海雾项只对月光生效。建议将可见度相关衰减传给水面着色器，使用当前实际相机到像素的 range，浓雾时以 1−exp(−3.912×range/Visibility) 趋向统一场景雾色。可用 frame.Fog 控制新增混合权重，Legacy 权重为零。保留近岸泡沫里 i.world.y+.02 的实际潮位影响。URP、色彩空间、水天衔接与近岸可读性须在实机检查。
- 近岸潮流接口适合船只受力与仪表读数。风速、雨量和能见度可以作为疲劳、事件、供给与市场所有者的后续输入，天气代码不主动修改这些数据。

本次没有改 Gameplay、shader 或存档，所有表现调整均为集成建议。

