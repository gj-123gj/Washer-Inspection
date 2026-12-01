namespace WasherInspectionCodex.Core;

public enum DeviceStatus { Disconnected, Connecting, Connected, Acquiring, Reconnecting, Faulted }
public enum PixelFormatKind { Mono8, Bgr24 }
public enum InspectionVerdict { Ok, Ng, Error }
public enum LogLevel { Debug, Information, Warning, Error }
public enum RuntimeMode { Simulation, Hardware }
public enum CameraMode { Simulation, Hik }
public enum VisionMode { Simulation, Halcon }
public enum PlcMode { Simulation, S7 }
