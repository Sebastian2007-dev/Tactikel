using System.Numerics;
using Xcom.Engine.Platform;

namespace Xcom.Engine.Scene;

/// <summary>
/// XCOM-style strategic overhead camera.
/// Orbits around a ground focus point.
/// WASD pans the focus point, Q/E snap-rotates 90 degrees, right mouse drag rotates, scroll wheel zooms.
/// </summary>
public sealed class Camera
{
    public Vector3 FocusPoint = Vector3.Zero;
    public float   Yaw        = MathF.PI / 4f;
    public float   Pitch      = 50f * MathF.PI / 180f;
    public float   Distance   = 18f;
    public float   PanSpeed   = 10f;

    private const float FieldOfView  = 50f * MathF.PI / 180f;
    private const float NearPlane    = 0.1f;
    private const float FarPlane     = 500f;
    private const float MinDistance  = 5f;
    private const float MaxDistance  = 40f;
    private const float RotationSmoothness = 14f;
    private const float PositionSmoothness = 12f;
    private const float ZoomSmoothness = 10f;
    private const float DragInputSmoothness = 20f;
    private const float DragRotateSensitivity = 0.01f;
    private const float MinPitch = 0f;
    private const float MaxPitch = MathF.PI / 2f;

    private Vector3 _targetFocusPoint;
    private float _targetYaw;
    private float _targetPitch;
    private float _targetDistance;
    private float _smoothedDragDeltaX;
    private float _smoothedDragDeltaY;

    public Camera()
    {
        _targetFocusPoint = FocusPoint;
        _targetYaw = Yaw;
        _targetPitch = Pitch;
        _targetDistance = Distance;
    }

    public void Update(InputSystem input, float dt)
    {
        input.CaptureMouse = input.IsKeyDown(Keys.MouseRight);

        float panSpeed = PanSpeed * (input.IsKeyDown(Keys.Shift) ? 2.5f : 1f) * dt;

        Vector3 forward = new(MathF.Sin(_targetYaw), 0f, MathF.Cos(_targetYaw));
        Vector3 right = new(MathF.Cos(_targetYaw), 0f, -MathF.Sin(_targetYaw));

        if (input.IsKeyDown(Keys.W)) _targetFocusPoint += forward * panSpeed;
        if (input.IsKeyDown(Keys.S)) _targetFocusPoint -= forward * panSpeed;
        if (input.IsKeyDown(Keys.A)) _targetFocusPoint += right * panSpeed;
        if (input.IsKeyDown(Keys.D)) _targetFocusPoint -= right * panSpeed;

        if (input.IsKeyJustDown(Keys.Q)) _targetYaw += MathF.PI / 2f;
        if (input.IsKeyJustDown(Keys.E)) _targetYaw -= MathF.PI / 2f;

        float dragInputT = DampFactor(DragInputSmoothness, dt);
        if (input.IsKeyDown(Keys.MouseRight))
        {
            _smoothedDragDeltaX = Lerp(_smoothedDragDeltaX, input.MouseDeltaX, dragInputT);
            _smoothedDragDeltaY = Lerp(_smoothedDragDeltaY, input.MouseDeltaY, dragInputT);
            _targetYaw -= _smoothedDragDeltaX * DragRotateSensitivity;
            _targetPitch += _smoothedDragDeltaY * DragRotateSensitivity;
        }
        else
        {
            _smoothedDragDeltaX = Lerp(_smoothedDragDeltaX, 0f, dragInputT);
            _smoothedDragDeltaY = Lerp(_smoothedDragDeltaY, 0f, dragInputT);
        }

        _targetPitch = Math.Clamp(_targetPitch, MinPitch, MaxPitch);
        _targetDistance = Math.Clamp(_targetDistance - input.MouseScrollDelta * 1.5f, MinDistance, MaxDistance);

        float positionT = DampFactor(PositionSmoothness, dt);
        float rotationT = DampFactor(RotationSmoothness, dt);
        float zoomT = DampFactor(ZoomSmoothness, dt);

        FocusPoint = Vector3.Lerp(FocusPoint, _targetFocusPoint, positionT);
        Yaw = LerpAngle(Yaw, _targetYaw, rotationT);
        Pitch = Lerp(Pitch, _targetPitch, rotationT);
        Distance = Lerp(Distance, _targetDistance, zoomT);
    }

    public Matrix4x4 GetViewProjection(float aspectRatio)
    {
        return GetViewProjection(aspectRatio, Vector3.Zero, 0f);
    }

    public Matrix4x4 GetViewProjection(float aspectRatio, Vector3 focusOffset, float distanceOffset)
    {
        Vector3 targetFocus = FocusPoint + focusOffset;
        Vector3 camPos = GetCameraPosition(distanceOffset, targetFocus);
        Matrix4x4 view = Matrix4x4.CreateLookAt(camPos, targetFocus, Vector3.UnitY);
        Matrix4x4 proj = Matrix4x4.CreatePerspectiveFieldOfView(FieldOfView, aspectRatio, NearPlane, FarPlane);
        return view * proj;
    }

    public Vector3 GetPosition()
    {
        return GetPosition(Vector3.Zero, 0f);
    }

    public Vector3 GetPosition(Vector3 focusOffset, float distanceOffset)
    {
        Vector3 targetFocus = FocusPoint + focusOffset;
        return GetCameraPosition(distanceOffset, targetFocus);
    }

    private Vector3 GetCameraPosition(float distanceOffset, Vector3 focusPoint)
    {
        float effectiveDistance = Math.Clamp(Distance + distanceOffset, MinDistance, MaxDistance);
        float h = effectiveDistance * MathF.Cos(Pitch);
        float v = effectiveDistance * MathF.Sin(Pitch);
        return focusPoint + new Vector3(
            -h * MathF.Sin(Yaw),
             v,
            -h * MathF.Cos(Yaw));
    }

    private static float DampFactor(float smoothness, float dt)
    {
        return 1f - MathF.Exp(-smoothness * dt);
    }

    private static float LerpAngle(float current, float target, float t)
    {
        float delta = WrapAngle(target - current);
        return current + delta * t;
    }

    private static float Lerp(float current, float target, float t)
    {
        return current + (target - current) * t;
    }

    private static float WrapAngle(float angle)
    {
        float twoPi = MathF.PI * 2f;
        angle %= twoPi;
        if (angle > MathF.PI) angle -= twoPi;
        if (angle < -MathF.PI) angle += twoPi;
        return angle;
    }
}
