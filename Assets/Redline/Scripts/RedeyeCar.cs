using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Redline
{
    /// <summary>Shared arcade controller, transmission and steering for all player vehicles.</summary>
    [DefaultExecutionOrder(-100)]
    public sealed class RedeyeCar : MonoBehaviour
    {
        // Legacy force curve and speed constants are the baseline for the arcade tuning.
        public const float Horsepower = 797f, TorqueNm = 959f, TopSpeedMph = 80f, TopSpeedMps = TopSpeedMph / 2.236936f;
        public const float MassKg = 2091f, RedlineRpm = 6500f;
        public const float ArcadeWheelbase = 2.7f;
        public static readonly float[] GearRatios = { 4.71f, 3.14f, 2.11f, 1.67f, 1.29f, 1f, .84f, .67f };
        public CircuitTrack Track { get; set; }
        public VehicleSpec Spec { get; private set; } = VehicleSpec.All[0];
        public Vector2 Velocity { get; private set; }
        public float Rpm { get; private set; } = 850;
        public float Throttle { get; private set; }
        public float Brake { get; private set; }
        public float Steering { get; private set; }
        public float Slip { get; private set; }
        public float Wheelspin { get; private set; }
        public TireSmoke Smoke { get; private set; }
        public float SpeedMph => Velocity.magnitude * 2.236936f;
        public float ForwardSpeed => Vector2.Dot(Velocity, transform.up);
        public int Gear { get; private set; } = 1;
        public bool IsGrass { get; private set; }
        public bool Running { get; set; }
        public bool Paused { get; set; }
        public bool Handbrake { get; private set; }
        public HellcatEngineAudio Engine { get; private set; }
        public ChargerVisual Visual { get; private set; }
        public bool ExternalInput;
        public Vector3 TestInput;
        public RallyHazards Hazards { get; set; }
        public bool IsOil { get; private set; }
        public bool IsOilSpinning { get; private set; }
        public bool OilSpinFinished => IsOilSpinning && oilSpinRemaining <= 0;
        public float LastHazardImpact { get; private set; }
        public bool HoldForThrottle { get; set; }
        public bool AutoDriving { get; private set; }
        public float GuidedDistance { get; private set; }
        public Vector3 RenderPosition => Visual ? Visual.transform.position : transform.position;
        public Quaternion RenderRotation => Visual ? Visual.transform.rotation : transform.rotation;
        Vector3 previousPosition, currentPosition;
        Quaternion previousRotation, currentRotation;
        float shiftTimer, shiftCooldown;
        float hazardCooldown, hazardYaw;
        float oilSpinRemaining, oilSpinDirection;
        float steeringTarget, yawRate, roll, pitch, previousRoll, previousPitch;
        float exitSpeed;
        TrailRenderer leftTrail, rightTrail;
        Material trailMaterial;

        StageIntro intro;
        public void Build(CircuitTrack track)
        {
            intro = GetComponentInParent<RedlineBootstrap>()?.Intro;
            Track = track;
            Visual = ChargerVisual.Create(transform, Spec);
            Engine = gameObject.AddComponent<HellcatEngineAudio>();
            ConfigureVehicle(VehicleSpec.All[0]);
            trailMaterial = new Material(Resources.Load<Shader>("RedlineUnlit"));
            leftTrail = MakeTrail(-.81f);
            rightTrail = MakeTrail(.81f);
            Smoke = gameObject.AddComponent<TireSmoke>();
            Smoke.Initialize(Visual.transform);
            ResetToStart();
        }

        public void ConfigureVehicle(VehicleSpec spec)
        {
            Spec = spec ?? VehicleSpec.All[0];
            Visual.SetVehicle(Spec);
            Engine.ConfigureVehicle(Spec);
        }

        TrailRenderer MakeTrail(float x)
        {
            var go = new GameObject("Rear tyre mark");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(x, -1.6f, .05f);
            var t = go.AddComponent<TrailRenderer>();
            t.sharedMaterial = trailMaterial;
            t.startColor = new Color(.045f, .046f, .04f, .29f);
            t.endColor = new Color(.045f, .046f, .04f, 0);
            t.startWidth = .27f; t.endWidth = .23f; t.time = 24;
            t.minVertexDistance = .3f; t.sortingOrder = 5; t.emitting = false;
            return t;
        }

        void OnDestroy()
        {
            if (trailMaterial) Destroy(trailMaterial);
        }

        public void ResetToStart()
        {
            transform.SetPositionAndRotation(Track.StartPosition, Quaternion.Euler(0, 0, Track.StartHeadingDegrees));
            Velocity = Vector2.zero; Rpm = 850; Gear = 1; shiftTimer = 0; shiftCooldown = 0;
            Throttle = Brake = Steering = Slip = 0;
            Visual.SetBrake(0);
            Wheelspin = 0;
            AutoDriving = false; GuidedDistance = 0; IsOil = false; LastHazardImpact = 0;
            hazardCooldown = hazardYaw = 0;
            IsOilSpinning = false;
            oilSpinRemaining = 0;
            ResetHandling();
            if (Smoke) Smoke.Clear();
            ResetPresentation();
            if (leftTrail) leftTrail.Clear();
            if (rightTrail) rightTrail.Clear();
        }

        public void Teleport(Vector2 position, float headingDegrees)
        {
            transform.SetPositionAndRotation(position, Quaternion.Euler(0, 0, headingDegrees));
            ResetHandling();
            if (Smoke) Smoke.Clear();
            ResetPresentation();
        }

        internal void RollingStart(CircuitTrack.Surface road, float speed)
        {
            Teleport(road.point, Vector2.SignedAngle(Vector2.up, road.tangent));
            HoldForThrottle = false;
            Velocity = road.tangent * speed;
            float shaft = speed / (2 * Mathf.PI * .355f) * 60 * 2.62f;
            Gear = 1;
            while (Gear < GearRatios.Length && shaft * GearRatios[Gear-1] > 6250) Gear++;
            Rpm = shaft * GearRatios[Gear-1];
            Engine.SetState(Rpm, 0, .1f, speed, 0);
        }

        public void BeginTunnelDrive(float distance)
        {
            AutoDriving = true; HoldForThrottle = false;
            GuidedDistance = distance;
            // Preserve steering, suspension and gearbox state. A crawling or
            // stopped car can pick up speed under its own power to clear the exit.
            exitSpeed = Mathf.Max(10, ForwardSpeed);
            Brake = 0;
            Handbrake = false;
        }

        void SteerToExit(CircuitTrack.Surface road, float speed)
        {
            // Aim ahead of the car along the real road. Continue the tangent
            // under the roof so the target never doubles back at the last metre.
            GuidedDistance = road.progress * Track.Length;
            float ahead = GuidedDistance + Mathf.Clamp(3 + speed * .32f, 6, 16);
            var aim = Track.GetAtDistance(ahead);
            Vector2 target = aim.point + aim.tangent * Mathf.Max(0, ahead - Track.Length);
            Vector2 delta = target - (Vector2)transform.position;
            float lateral = Vector2.Dot(delta, transform.right);
            float curvature = 2 * lateral / Mathf.Max(1, delta.sqrMagnitude);
            float wheelAngle = Mathf.Atan(curvature * ArcadeWheelbase) * Mathf.Rad2Deg;
            float steeringLock = SteeringLockDegrees(speed * TopSpeedMph / Spec.SteeringTopMph);
            steeringTarget = Vector2.Dot(delta, transform.up) < 0 ? Mathf.Sign(lateral)
                : Mathf.Clamp(wheelAngle / steeringLock, -1, 1);
        }

        void ResetPresentation()
        {
            previousPosition = currentPosition = transform.position;
            previousRotation = currentRotation = transform.rotation;
            previousRoll = roll;
            previousPitch = pitch;
            if (Visual)
            {
                Visual.transform.SetPositionAndRotation(currentPosition, currentRotation);
                Visual.SetSuspension(roll, pitch);
            }
        }

        void ResetHandling()
        {
            Steering = steeringTarget = 0;
            yawRate = roll = pitch = previousRoll = previousPitch = 0;
        }

        void LateUpdate()
        {
            if (!Visual) return;
            // Present between two completed simulation poses at the display's frame rate.
            // The root remains the authoritative fixed-step physics pose.
            float alpha = Paused || !Running ? 1 : Mathf.Clamp01((float)((Time.timeAsDouble - Time.fixedTimeAsDouble) / Time.fixedDeltaTime));
            Visual.transform.SetPositionAndRotation(Vector3.Lerp(previousPosition, currentPosition, alpha),
                Quaternion.Slerp(previousRotation, currentRotation, alpha));
            Visual.SetSuspension(Mathf.Lerp(previousRoll, roll, alpha), Mathf.Lerp(previousPitch, pitch, alpha));
        }

        void Update()
        {
            if (intro != null && intro.Active) { Throttle = Brake = steeringTarget = 0; Handbrake = false; return; }
            if (AutoDriving || ExternalInput) return;
            float gas = 0, brake = 0, steer = 0;
            bool hand = false;
#if ENABLE_INPUT_SYSTEM
            var k = Keyboard.current;
            if (k != null)
            {
                gas = k.wKey.isPressed || k.upArrowKey.isPressed ? 1 : 0;
                brake = k.sKey.isPressed || k.downArrowKey.isPressed ? 1 : 0;
                steer = (k.dKey.isPressed || k.rightArrowKey.isPressed ? 1 : 0) - (k.aKey.isPressed || k.leftArrowKey.isPressed ? 1 : 0);
                hand = k.spaceKey.isPressed;
            }
            var pad = Gamepad.current;
            if (pad != null)
            {
                gas = Mathf.Max(gas, pad.rightTrigger.ReadValue());
                brake = Mathf.Max(brake, pad.leftTrigger.ReadValue());
                float stick = pad.leftStick.x.ReadValue();
                if (Mathf.Abs(stick) > .1f)
                    steer = Mathf.Sign(stick) * Mathf.InverseLerp(.1f, 1, Mathf.Abs(stick));
                hand |= pad.buttonSouth.isPressed;
            }
#endif
            Throttle = Running && !Paused ? gas : 0;
            Brake = Running && !Paused ? brake : 0;
            steeringTarget = Running && !Paused ? steer : 0;
            Handbrake = Running && !Paused && hand;
        }

        void FixedUpdate()
        {
            if (!Running || Paused)
            {
                ResetPresentation();
                Engine.SetPaused(true);
                if (Smoke) Smoke.SetState(0, Velocity, true);
                leftTrail.emitting = rightTrail.emitting = false;
                return;
            }
            // Keep external editor repositioning and recovery free of interpolation streaks.
            if ((transform.position - currentPosition).sqrMagnitude > .0001f || Quaternion.Angle(transform.rotation, currentRotation) > .01f)
                ResetPresentation();
            previousPosition = transform.position;
            previousRotation = transform.rotation;
            previousRoll = roll;
            previousPitch = pitch;
            Engine.SetPaused(false);
            if (intro != null && intro.Active) { Engine.SetState(850,0,0,0,0); return; }
            float dt = Time.fixedDeltaTime;
            if (ExternalInput && !AutoDriving)
            {
                Throttle = Mathf.Clamp01(TestInput.x);
                Brake = Mathf.Clamp01(TestInput.y);
                steeringTarget = Mathf.Clamp(TestInput.z, -1, 1);
                Handbrake = false;
            }
            Visual.SetBrake(Brake + (Handbrake ? 1 : 0));
            if (HoldForThrottle && Throttle <= .05f)
            {
                Velocity = Vector2.zero; Brake = Steering = 0;
                Engine.SetState(850,0,0,0,0);
                currentPosition = transform.position; currentRotation = transform.rotation;
                return;
            }
            HoldForThrottle = false;
            Vector2 forward = transform.up, right = transform.right;
            float fwd = Vector2.Dot(Velocity, forward);
            float side = Vector2.Dot(Velocity, right);
            var surface = Track.GetNearest(transform.position);
            var hazard = Hazards && !AutoDriving ? Hazards.Sample(transform.position) : new RallyHazards.HazardSurface { GripMultiplier = 1 };
            IsOil = hazard.IsOil;
            if (!IsOilSpinning && Track.IsGriefer && IsOil && Velocity.sqrMagnitude > 2.25f)
            {
                IsOilSpinning = true;
                oilSpinRemaining = .72f;
                oilSpinDirection = side < 0 ? -1 : 1;
            }
            if (IsOilSpinning)
            {
                oilSpinRemaining = Mathf.Max(0, oilSpinRemaining - dt);
                transform.Rotate(0, 0, oilSpinDirection * 315 * dt);
                Velocity *= Mathf.Exp(-2.5f * dt);
                transform.position += (Vector3)(Velocity * dt);
                Slip = 1;
                Engine.SetState(Rpm, 0, .1f, Velocity.magnitude, Slip);
                if (Smoke) Smoke.SetState(.55f, Velocity, false);
                currentPosition = transform.position;
                currentRotation = transform.rotation;
                return;
            }
            hazardCooldown = Mathf.Max(0, hazardCooldown - dt);
            LastHazardImpact = Mathf.MoveTowards(LastHazardImpact,0,dt*.5f);
            if (hazard.Impact > 0 && hazardCooldown <= 0 && Velocity.magnitude > 1.5f)
            {
                float retained = 1 - hazard.Impact * .55f;
                Velocity *= retained; fwd *= retained; side *= retained;
                LastHazardImpact = hazard.Impact; hazardCooldown = .65f;
                hazardYaw = hazard.YawKick * Mathf.Deg2Rad;
            }
            IsGrass = surface.distance > Track.roadHalfWidth + Track.sidewalkWidth;
            float speed = Mathf.Abs(fwd);
            if (AutoDriving) SteerToExit(surface, speed);
            StepSteering(speed, dt);
            float originalForward = fwd;
            float powerScale = Spec.Acceleration / VehicleSpec.All[0].Acceleration;
            float traction = IsGrass ? 7.8f * powerScale : Spec.Acceleration;
            traction *= hazard.GripMultiplier;
            float torque = EngineTorque(Rpm) * powerScale;
            float force = torque * GearRatios[Gear - 1] * 2.62f * 1.04f / .355f;
            float available = Mathf.Min(force / MassKg, traction);
            if (fwd > 0) available *= 1 - Mathf.InverseLerp(Spec.TopMps - 6f, Spec.TopMps + 1.5f, speed);
            if (shiftTimer > 0) available *= .28f;
            if (Handbrake) available *= .35f;
            float resistance = (.55f * speed * speed + 300) / MassKg;
            // Scrubbing the front tyres at high lock costs a little exit speed.
            // Leave small corrections, grass recovery and straight-line power alone.
            if (!IsGrass)
            {
                float scrub = Mathf.InverseLerp(.55f, 1, Mathf.Abs(Steering));
                resistance += 2.4f * scrub * scrub * Mathf.InverseLerp(17, Spec.TopMps, speed);
            }
            resistance += hazard.Drag;
            float coast = fwd > 0 ? Mathf.InverseLerp(3, 16, speed) * .85f : 0;
            if (AutoDriving)
            {
                // Balance drag with throttle, correcting small losses in a turn
                // or a shift without imposing a new velocity on the vehicle.
                float demand = resistance + coast + 5 * (exitSpeed - fwd);
                Throttle = exitSpeed >= Spec.TopMps - .05f ? 1 : Mathf.Clamp01(demand / (available + coast));
            }
            float accel = available * Throttle;
            resistance += (1 - Throttle) * coast;
            float braking = Brake * Spec.Braking * (IsGrass ? 6.4f / 15f : 1f) + (Handbrake ? 4.4f : 0);
            if (fwd > .2f) fwd = Mathf.Max(0, fwd + (accel - resistance - braking) * dt);
            else if (fwd < -.2f && Throttle > 0) fwd = Mathf.MoveTowards(fwd, 0, 10f * Throttle * dt);
            else if (Brake > 0 && Throttle == 0 && !Handbrake) fwd = Mathf.Max(-10, fwd - 3.5f * Brake * dt);
            else if (Throttle > 0) fwd = Mathf.Max(0, fwd + (accel - resistance) * dt);
            else fwd = Mathf.MoveTowards(fwd, 0, (resistance + braking) * dt);
            if (IsGrass) fwd *= Mathf.Exp(-.10f * dt);
            fwd = Mathf.Clamp(fwd, -10, Spec.TopMps);
            float tireSlip = StepHandling(forward, right, originalForward, fwd, side, hazard.GripMultiplier, dt);
            Velocity = Vector2.ClampMagnitude(Velocity, Spec.TopMps);
            transform.position += (Vector3)(Velocity * dt);
            Slip = Mathf.Clamp01(tireSlip + (Throttle > .8f && speed < 9 ? .24f : 0) + (Handbrake && speed > 4 ? .55f : 0));
            // Rear-drive traction demand exceeds the available road grip under a hard launch.
            float excessDrive = Mathf.Clamp01((force * Throttle / MassKg - traction) / (traction * .5f));
            float launchFlare = Mathf.InverseLerp(.65f, 1, Throttle) * .48f * (1 - Mathf.SmoothStep(0, 1, speed / 4));
            float lowSpeedFade = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(7, 16, speed));
            bool rearTyresOnRoad = surface.distance < Track.roadHalfWidth && fwd >= -.1f;
            Wheelspin = rearTyresOnRoad && Throttle > .65f ? Mathf.Max(excessDrive, launchFlare) * lowSpeedFade : 0;
            Slip = Mathf.Max(Slip, Wheelspin * .55f);
            if (Smoke) Smoke.SetState(Wheelspin, Velocity, false);
            shiftTimer = Mathf.Max(0, shiftTimer - dt); shiftCooldown = Mathf.Max(0, shiftCooldown - dt);
            float wheelRpm = speed / (2 * Mathf.PI * .355f) * 60f;
            float lockedRpm = wheelRpm * GearRatios[Gear - 1] * 2.62f;
            float targetRpm = Mathf.Max(850 + Throttle * 400, lockedRpm);
            if (speed < 12) targetRpm = Mathf.Max(targetRpm, 850 + Throttle * 2100 * Mathf.Clamp01(1 - speed / 16));
            if (shiftCooldown == 0 && shiftTimer == 0)
            {
                if (lockedRpm > 6250 && Gear < 8) Shift(1);
                else if (lockedRpm < (Throttle > .65f ? 2850 : 1700) && Gear > 1) Shift(-1);
            }
            float revResponse = shiftTimer > 0 ? 19 * VehicleSpec.All[0].ShiftSeconds / Spec.ShiftSeconds : 10;
            Rpm = Mathf.Lerp(Rpm, Mathf.Clamp(targetRpm, 780, RedlineRpm), 1 - Mathf.Exp(-dt * revResponse));
            float load = Mathf.Clamp01(Throttle * (.55f + .45f * speed / 28));
            Engine.SetState(Rpm, Throttle, load, Velocity.magnitude, Slip);
            Visual.SetSteer(Steering);
            bool marking = !IsGrass && Slip > .22f && speed > 3;
            leftTrail.emitting = rightTrail.emitting = marking;
            // Keep recoverable when driven far out of the circuit.
            if (!Track.IsRally && surface.distance > 230) ResetToStart();
            currentPosition = transform.position;
            currentRotation = transform.rotation;
        }

        void StepSteering(float speed, float dt)
        {
            dt *= Spec.Response;
            // Unwind first on direction changes, spending any remaining time
            // turning the other way. Even a very small correction starts immediately.
            if (Steering * steeringTarget < 0)
            {
                const float unwind = 32f;
                float toCenter = Mathf.Abs(Steering) / unwind;
                Steering = Mathf.MoveTowards(Steering, 0, unwind * dt);
                if (dt <= toCenter) return;
                dt -= toCenter;
            }
            float rate = 23f;
            if (Mathf.Abs(steeringTarget) > Mathf.Abs(Steering))
            {
                float initial = Mathf.Lerp(7.4f, 5.8f, Mathf.InverseLerp(10, Spec.SteeringTopMph / 2.236936f, speed));
                rate = Mathf.SmoothStep(initial, 13.2f, Mathf.Abs(Steering) / .65f);
            }
            Steering = Mathf.MoveTowards(Steering, steeringTarget, rate * dt);
        }

        float StepHandling(Vector2 forward, Vector2 right, float incomingSpeed, float drivenSpeed,
            float sideSpeed, float surfaceGrip, float dt)
        {
            float speed = Mathf.Abs(incomingSpeed);
            // Continue the Viper's decreasing lock and yaw curves above 92 mph
            // instead of multiplying the Revuelto's turn rate by its higher cap.
            float speedScale = Spec.SteeringTopMph / TopSpeedMph;
            float wheelAngle = Steering * SteeringLockDegrees(speed / speedScale) * Mathf.Deg2Rad;
            float turnRate = Mathf.Tan(wheelAngle) * drivenSpeed / ArcadeWheelbase;
            if (Handbrake) turnRate *= 1.12f;
            float maxTurnRate = MaxTurnRate(speed / speedScale) * speedScale;
            float targetYaw = Mathf.Clamp(turnRate, -maxTurnRate, maxTurnRate) * surfaceGrip;
            bool unwinding = yawRate * targetYaw <= 0 || Mathf.Abs(targetYaw) < Mathf.Abs(yawRate);
            yawRate = Mathf.Lerp(yawRate, targetYaw, 1 - Mathf.Exp(-dt * Spec.Response * (unwinding ? 48 : 34)));
            float turn = -yawRate * Mathf.Rad2Deg * dt;
            // Ordinary steering takes the car's momentum with it. Handbrake and actual impacts can still break traction.
            float headingGrip = (Handbrake ? .18f : 1 - (IsGrass ? .19f : .12f) / Spec.Stability) * surfaceGrip;
            Vector2 steeredVelocity = Quaternion.Euler(0, 0, turn * headingGrip) * (forward * drivenSpeed + right * sideSpeed);
            transform.Rotate(0, 0, turn + hazardYaw * Mathf.Rad2Deg * dt);
            hazardYaw *= Mathf.Exp(-dt * 3.5f);
            forward = transform.up;
            right = transform.right;
            float lateralGrip = (Handbrake ? 2.7f : IsGrass ? 18f : 23f) * surfaceGrip * Spec.Stability;
            float lateralSpeed = Vector2.Dot(steeredVelocity, right) * Mathf.Exp(-dt * lateralGrip);
            Velocity = forward * Vector2.Dot(steeredVelocity, forward) + right * lateralSpeed;
            float response = 1 - Mathf.Exp(-dt * 11);
            roll = Mathf.Lerp(roll, Mathf.Clamp(yawRate * speed * .18f, -5, 5), response);
            pitch = Mathf.Lerp(pitch, Mathf.Clamp((incomingSpeed - drivenSpeed) * .29f / dt, -4, 4), response);
            return Mathf.Clamp01(Mathf.Abs(lateralSpeed) / 5);
        }

        void Shift(int direction)
        {
            Gear = Mathf.Clamp(Gear + direction, 1, 8);
            shiftTimer = Spec.ShiftSeconds;
            shiftCooldown = 4 * shiftTimer;
            Engine.TriggerShift();
        }

        static float MaxTurnRate(float speed) => Mathf.Lerp(3.05f, 1.85f, Mathf.InverseLerp(21, 69, speed));

        // Limit the wheel angle before scaling by input. Otherwise, at 80 mph
        // the yaw cap flattens the entire second half of the steering range.
        public static float SteeringLockDegrees(float speed) =>
            Mathf.Min(39f, Mathf.Atan2(MaxTurnRate(speed) * ArcadeWheelbase, speed) * Mathf.Rad2Deg);

        public static float EngineTorque(float rpm)
        {
            if (rpm < 2500) return Mathf.Lerp(600, 875, Mathf.InverseLerp(800, 2500, rpm));
            if (rpm < 4500) return Mathf.Lerp(875, TorqueNm, Mathf.InverseLerp(2500, 4500, rpm));
            return Mathf.Lerp(TorqueNm, 900, Mathf.InverseLerp(4500, 6500, rpm));
        }
    }
}
