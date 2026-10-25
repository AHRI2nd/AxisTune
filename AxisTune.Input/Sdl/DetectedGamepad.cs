namespace AxisTune.Input.Sdl;

/// <summary>
/// 감지된 컨트롤러 정보. <see cref="DevicePath"/>는 열거 시 PnP identity 확인에
/// 쓰며, <see cref="Vendor"/>/<see cref="Product"/>만으로 가상 패드를 추정하지 않는다.
/// </summary>
public sealed record DetectedGamepad(
    uint InstanceId,
    string Name,
    GamepadKind Kind,
    ushort Vendor,
    ushort Product,
    bool IsGamepad,
    string? DevicePath = null,
    bool IsVirtual = false)
{
}
