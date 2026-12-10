using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Redline
{
    /// <summary>Metre-scale axle grip, load transfer and a Redeye powertrain.</summary>
    [DefaultExecutionOrder(-100)]
    public sealed class RedeyeCar : MonoBehaviour
    {
        public const float Horsepower = 797f, TorqueNm = 959f, TopSpeedMps = 90.751f;
        public const float MassKg = 2091f, RedlineRpm = 6500f;
        const float FrontAxle = 1.43f, RearAxle = 1.62f;
        const float YawInertiaPerMass = 2.45f;
        public static readonly float[] GearRatios = { 4.71f, 3.14f, 2.11f, 1.67f, 1.29f, 1f, .84f, .67f };
        public CircuitTrack Track { get; set; }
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
        public bool IsMud { get; private set; }
        public bool IsMudSpinning { get; private set; }
        public bool MudSpinFinished => IsMudSpinning && mudSpinRemaining <= 0;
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
        float mudSpinRemaining, mudSpinDirection;
        float yawRate, loadTransfer, roll, pitch, previousRoll, previousPitch;
        public float BodyRoll => roll;
        Vector2 guideOffset;
        TrailRenderer leftTrail, rightTrail;

        public void Build(CircuitTrack track)
        {
            Track = track;
            Visual = ChargerVisual.Create(transform);
            Engine = gameObject.AddComponent<HellcatEngineAudio>();
            leftTrail = MakeTrail(-.81f);
            rightTrail = MakeTrail(.81f);
            Smoke = gameObject.AddComponent<TireSmoke>();
            Smoke.Initialize(Visual.transform);
            ResetToStart();
        }

        TrailRenderer MakeTrail(float x)
        {
            var go = new GameObject("Rear tyre mark");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(x, -1.6f, .05f);
            var t = go.AddComponent<TrailRenderer>();
            t.material = new Material(Resources.Load<Shader>("RedlineUnlit"));
            t.startColor = new Color(.045f, .046f, .04f, .29f);
            t.endColor = new Color(.045f, .046f, .04f, 0);
            t.startWidth = .27f; t.endWidth = .23f; t.time = 24;
            t.minVertexDistance = .3f; t.sortingOrder = 5; t.emitting = false;
            return t;
        }

        public void ResetToStart()
        {
            transform.SetPositionAndRotation(Track.StartPosition, Quaternion.Euler(0, 0, Track.StartHeadingDegrees));
            Velocity = Vector2.zero; Rpm = 850; Gear = 1; shiftTimer = 0; shiftCooldown = 0;
            Throttle = Brake = Steering = Slip = 0;
            Wheelspin = 0;
            AutoDriving = false; IsMud = false; LastHazardImpact = 0;
            hazardCooldown = hazardYaw = 0;
            IsMudSpinning = false;
            mudSpinRemaining = 0;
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

        public void BeginTunnelDrive(float distance)
        {
            AutoDriving = true; HoldForThrottle = false;
            ResetHandling();
            GuidedDistance = distance;
            guideOffset = (Vector2)transform.position - Track.GetAtDistance(distance).point;
            if (Smoke) Smoke.Clear();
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
            yawRate = loadTransfer = roll = pitch = previousRoll = previousPitch = 0;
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
            if (AutoDriving) { Throttle = .23f; Brake = Steering = 0; Handbrake = false; return; }
            if (ExternalInput)
            {
                Throttle = Mathf.Clamp01(TestInput.x); Brake = Mathf.Clamp01(TestInput.y);
                Steering = Mathf.Clamp(TestInput.z, -1, 1); Handbrake = false;
                return;
            }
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
                if (Mathf.Abs(pad.leftStick.x.ReadValue()) > .1f) steer = pad.leftStick.x.ReadValue();
                hand |= pad.buttonSouth.isPressed;
            }
#endif
            Throttle = Running && !Paused ? gas : 0;
            Brake = Running && !Paused ? brake : 0;
            Steering = Mathf.MoveTowards(Steering, Running && !Paused ? steer : 0, Time.unscaledDeltaTime * 8.5f);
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
            float dt = Time.fixedDeltaTime;
            if (AutoDriving)
            {
                GuidedDistance = Mathf.Min(Track.Length, GuidedDistance + 12 * dt);
                var guide = Track.GetAtDistance(GuidedDistance);
                guideOffset *= Mathf.Exp(-dt * 2.5f);
                Vector2 next = guide.point + guideOffset;
                Velocity = (next - (Vector2)transform.position) / dt;
                transform.position = next;
                float heading = Mathf.Atan2(guide.tangent.y, guide.tangent.x) * Mathf.Rad2Deg - 90;
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.Euler(0,0,heading), 1-Mathf.Exp(-dt*5));
                Rpm = Mathf.Lerp(Rpm, 1900, 1-Mathf.Exp(-dt*4)); Gear = 2; Wheelspin = Slip = 0;
                Engine.SetState(Rpm,.23f,.28f,12,0);
                Visual.SetBrake(0); Visual.SetSteer(0);
                if (Smoke) Smoke.SetState(0,Velocity,false);
                leftTrail.emitting = rightTrail.emitting = false;
                currentPosition = transform.position; currentRotation = transform.rotation;
                return;
            }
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
            var hazard = Hazards ? Hazards.Sample(transform.position) : new RallyHazards.HazardSurface { GripMultiplier = 1 };
            IsMud = hazard.IsMud;
            if (!IsMudSpinning && Track.IsGriefer && IsMud && Velocity.sqrMagnitude > 2.25f)
            {
                IsMudSpinning = true;
                mudSpinRemaining = .72f;
                mudSpinDirection = side < 0 ? -1 : 1;
            }
            if (IsMudSpinning)
            {
                mudSpinRemaining = Mathf.Max(0, mudSpinRemaining - dt);
                transform.Rotate(0, 0, mudSpinDirection * 315 * dt);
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
            float originalForward = fwd;
            float traction = IsGrass ? 7.8f : 10.7f;
            traction *= hazard.GripMultiplier;
            float torque = EngineTorque(Rpm);
            float force = torque * GearRatios[Gear - 1] * 2.62f * 1.04f / .355f;
            float accel = Mathf.Min(force / MassKg, traction) * Throttle;
            if (shiftTimer > 0) accel *= .28f;
            if (Handbrake) accel *= .35f;
            float resistance = (.55f * speed * speed + 300) / MassKg;
            resistance += hazard.Drag;
            if (fwd > 0) resistance += (1 - Throttle) * Mathf.InverseLerp(3, 16, speed) * .85f;
            float braking = Brake * (IsGrass ? 6.4f : 15f) + (Handbrake ? 4.4f : 0);
            if (fwd > .2f) fwd = Mathf.Max(0, fwd + (accel - resistance - braking) * dt);
            else if (fwd < -.2f && Throttle > 0) fwd = Mathf.MoveTowards(fwd, 0, 10f * Throttle * dt);
            else if (Brake > 0 && Throttle == 0 && !Handbrake) fwd = Mathf.Max(-10, fwd - 3.5f * Brake * dt);
            else if (Throttle > 0) fwd = Mathf.Max(0, fwd + (accel - resistance) * dt);
            else fwd = Mathf.MoveTowards(fwd, 0, (resistance + braking) * dt);
            if (IsGrass) fwd *= Mathf.Exp(-.17f * dt);
            fwd = Mathf.Clamp(fwd, -10, TopSpeedMps);
            float tireSlip = StepHandling(forward, right, originalForward, fwd, side, accel, braking, hazard.GripMultiplier, dt);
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
            Rpm = Mathf.Lerp(Rpm, Mathf.Clamp(targetRpm, 780, RedlineRpm), 1 - Mathf.Exp(-dt * (shiftTimer > 0 ? 19 : 10)));
            float load = Mathf.Clamp01(Throttle * (.55f + .45f * speed / 28));
            Engine.SetState(Rpm, Throttle, load, Velocity.magnitude, Slip);
            Visual.SetBrake(Brake + (Handbrake ? 1 : 0));
            Visual.SetSteer(Steering);
            bool marking = !IsGrass && Slip > .22f && speed > 3;
            leftTrail.emitting = rightTrail.emitting = marking;
            // Keep recoverable when driven far out of the circuit.
            if (!Track.IsRally && surface.distance > 230) ResetToStart();
            currentPosition = transform.position;
            currentRotation = transform.rotation;
        }

        float StepHandling(Vector2 forward, Vector2 right, float incomingSpeed, float drivenSpeed,
            float sideSpeed, float drive, float braking, float surfaceGrip, float dt)
        {
            float speed = Mathf.Abs(incomingSpeed);
            float wheelAngle = Steering * SteeringLockDegrees(speed) * Mathf.Deg2Rad;
            float lowSpeedYaw = Mathf.Tan(wheelAngle) * drivenSpeed / (FrontAxle + RearAxle);
            float dynamicWeight = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(2.5f, 8f, speed));
            float longitudinalChange = (drivenSpeed - incomingSpeed) / dt;

            // Lift or brake to put weight on the front tires. Drive uses part of the rear tires' grip.
            float targetTransfer = Mathf.Clamp(-longitudinalChange * .0105f, -.105f, .155f);
            loadTransfer = Mathf.Lerp(loadTransfer, targetTransfer, 1 - Mathf.Exp(-dt * 9));
            float frontLoad = .53f + loadTransfer;
            float rearLoad = 1 - frontLoad;
            float lateralGrip = (IsGrass ? 8.2f : 14.4f) * surfaceGrip;
            float frontBudget = CorneringBudget(lateralGrip * frontLoad, braking * .50f);
            float rearBudget = CorneringBudget(lateralGrip * rearLoad, drive * .51f - braking * .27f);
            if (Handbrake) rearBudget *= .43f;

            float slipSpeed = Mathf.Max(5f, speed);
            float frontSlip = wheelAngle * (incomingSpeed < 0 ? -1 : 1)
                - Mathf.Atan2(sideSpeed + yawRate * FrontAxle, slipSpeed);
            float rearSlip = -Mathf.Atan2(sideSpeed - yawRate * RearAxle, slipSpeed);
            float frontForce = Mathf.Clamp(52 * frontLoad * frontSlip, -frontBudget, frontBudget);
            float rearForce = Mathf.Clamp(64 * rearLoad * rearSlip, -rearBudget, rearBudget);
            float lateralAcceleration = frontForce + rearForce;
            float yawAcceleration = (frontForce * FrontAxle - rearForce * RearAxle) / YawInertiaPerMass;
            yawRate += yawAcceleration * dt * dynamicWeight;
            yawRate = Mathf.Lerp(yawRate, lowSpeedYaw, (1 - dynamicWeight) * (1 - Mathf.Exp(-dt * 15)));
            yawRate = Mathf.Clamp(yawRate, -2.45f, 2.45f);
            transform.Rotate(0, 0, (-yawRate + hazardYaw) * Mathf.Rad2Deg * dt);
            hazardYaw *= Mathf.Exp(-dt * 3.5f);

            // At parking speed, blend in wheel geometry. At speed, keep momentum in world space.
            float parkingSideSpeed = lowSpeedYaw * RearAxle;
            float parkingAcceleration = (parkingSideSpeed - sideSpeed) * 10;
            float appliedLateral = Mathf.Lerp(parkingAcceleration, lateralAcceleration, dynamicWeight);
            Velocity = forward * drivenSpeed + right * (sideSpeed + appliedLateral * dt);
            if (speed < 2.5f && Mathf.Abs(drivenSpeed) > .01f)
            {
                float steeringBlend = 1 - Mathf.Exp(-dt * 12);
                Vector2 parkingVelocity = (Vector2)transform.up * drivenSpeed + (Vector2)transform.right * parkingSideSpeed;
                Velocity = Vector2.Lerp(Velocity, parkingVelocity, steeringBlend);
            }

            float suspensionResponse = 1 - Mathf.Exp(-dt * 7);
            roll = Mathf.Lerp(roll, Mathf.Clamp(appliedLateral * 1.05f, -13, 13), suspensionResponse);
            pitch = Mathf.Lerp(pitch, Mathf.Clamp(-longitudinalChange * .56f, -6, 8), suspensionResponse);
            return Mathf.InverseLerp(.11f, .44f, Mathf.Max(Mathf.Abs(frontSlip), Mathf.Abs(rearSlip))) * dynamicWeight;
        }

        static float CorneringBudget(float grip, float longitudinal)
        {
            return Mathf.Sqrt(Mathf.Max(grip * grip * .15f, grip * grip - longitudinal * longitudinal));
        }

        void Shift(int direction)
        {
            Gear = Mathf.Clamp(Gear + direction, 1, 8);
            shiftTimer = .10f; shiftCooldown = .40f; Engine.TriggerShift();
        }

        public static float SteeringLockDegrees(float speed) => Mathf.Lerp(35f, 5.8f, Mathf.Clamp01(speed / 59f));

        public static float EngineTorque(float rpm)
        {
            if (rpm < 2500) return Mathf.Lerp(600, 875, Mathf.InverseLerp(800, 2500, rpm));
            if (rpm < 4500) return Mathf.Lerp(875, TorqueNm, Mathf.InverseLerp(2500, 4500, rpm));
            return Mathf.Lerp(TorqueNm, 900, Mathf.InverseLerp(4500, 6500, rpm));
        }
    }
}
