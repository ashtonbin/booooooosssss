param([string]$ProjectRoot = (Split-Path $PSScriptRoot -Parent))
$ErrorActionPreference = 'Stop'

# Run the production longitudinal integration and gearbox code without needing a second Unity editor.
# Visuals, steering and track surfaces still need the normal in-editor play check.
$sourcePath = Join-Path $ProjectRoot 'Assets/Redline/Scripts/RedeyeCar.cs'
$source = [IO.File]::ReadAllText($sourcePath)
function Require-Match([string]$Pattern, [string]$Label) {
    $match = [regex]::Match($source, $Pattern, [Text.RegularExpressions.RegexOptions]::Singleline)
    if (-not $match.Success) { throw "Cannot extract $Label from RedeyeCar.cs. Update the verification boundary after the controller refactor." }
    return $match.Value
}
$constants = ([regex]::Matches($source, 'public const float[^;]+;') | ForEach-Object { $_.Value }) -join "`n"
$ratios = Require-Match 'public static readonly float\[\] GearRatios[^;]+;' 'gear ratios'
$drive = Require-Match 'float traction =.*?(?=\s*// Retain velocity)' 'drive integration'
$gearbox = Require-Match 'shiftTimer = Mathf.Max\(0, shiftTimer - dt\);.*?(?=\s*float load =)' 'gearbox integration'
$torque = Require-Match 'public static float EngineTorque\(float rpm\).*?\n        \}' 'torque curve'
$shift = Require-Match 'void Shift\(int direction\).*?\n        \}' 'shift logic'
$shift = $shift.Replace('Engine.TriggerShift();', 'ShiftCount++;')
$namespace = 'RedeyePerformance_' + [Guid]::NewGuid().ToString('N')
$code = @"
using System;
namespace $namespace {
static class Mathf {
 public const float PI=(float)Math.PI;
 public static float Abs(float a){return Math.Abs(a);}
 public static float Min(float a,float b){return Math.Min(a,b);}
 public static float Max(float a,float b){return Math.Max(a,b);}
 public static float Clamp(float x,float a,float b){return Math.Max(a,Math.Min(b,x));}
 public static int Clamp(int x,int a,int b){return Math.Max(a,Math.Min(b,x));}
 public static float Clamp01(float x){return Clamp(x,0,1);}
 public static float Exp(float x){return (float)Math.Exp(x);}
 public static float Lerp(float a,float b,float t){return a+(b-a)*Clamp01(t);}
 public static float InverseLerp(float a,float b,float v){return Clamp01((v-a)/(b-a));}
 public static float MoveTowards(float a,float b,float d){return Math.Abs(b-a)<=d?b:a+Math.Sign(b-a)*d;}
}
public class Model {
 $constants
 $ratios
 public float Velocity, Rpm=850, Throttle, Brake;
 public bool IsGrass, Handbrake;
 public int Gear=1, ShiftCount;
 float shiftTimer,shiftCooldown;
 public void Step(){
  float dt=.01f, fwd=Velocity;
  float speed=Math.Abs(fwd);
  $drive
  $gearbox
  Velocity=fwd;
 }
 $shift
 $torque
}
}
"@
Add-Type -TypeDefinition $code -Language CSharp
$modelType = ($namespace + '.Model') -as [type]
function New-Model { return [Activator]::CreateInstance($modelType) }
function Assert-Result([bool]$Condition, [string]$Message) { if (-not $Condition) { throw "FAILED: $Message" } }

$car = New-Model
$car.Throttle = 1
$zeroToSixty = $null
$lastGear = 1
$lastShiftAt = -100.0
$minimumShiftGap = 100.0
$maxSpeed = 0.0
for ($i = 0; $i -lt 30000; $i++) {
    $car.Step()
    $seconds = ($i + 1) * .01
    $mph = $car.Velocity * 2.236936
    if ($null -eq $zeroToSixty -and $mph -ge 60) { $zeroToSixty = $seconds }
    if ($car.Gear -ne $lastGear) {
        $minimumShiftGap = [Math]::Min($minimumShiftGap, $seconds - $lastShiftAt)
        $lastShiftAt = $seconds
        $lastGear = $car.Gear
    }
    $maxSpeed = [Math]::Max($maxSpeed, $mph)
    Assert-Result (-not [float]::IsNaN($car.Velocity) -and -not [float]::IsInfinity($car.Velocity)) 'velocity must remain finite'
}
$terminalMph = $car.Velocity * 2.236936
$terminalGear = $car.Gear
$brakeCar = New-Model
$brakeCar.Velocity = 60 / 2.236936
$brakeCar.Brake = 1
$stopDistance = 0.0
$stopSeconds = 0.0
while ($brakeCar.Velocity -gt .01 -and $stopSeconds -lt 8) {
    $brakeCar.Step()
    $stopDistance += [Math]::Max(0, $brakeCar.Velocity) * .01
    $stopSeconds += .01
}
$reverseCar = New-Model
$reverseCar.Brake = 1
for ($i = 0; $i -lt 1000; $i++) { $reverseCar.Step() }

$results = [ordered]@{
    zeroToSixtySeconds = [Math]::Round($zeroToSixty, 2)
    maximumMph = [Math]::Round($maxSpeed, 2)
    terminalMph = [Math]::Round($terminalMph, 2)
    terminalGear = $terminalGear
    minimumGearChangeGapSeconds = [Math]::Round($minimumShiftGap, 2)
    sixtyToStopSeconds = [Math]::Round($stopSeconds, 2)
    sixtyToStopMetres = [Math]::Round($stopDistance, 2)
    reverseAfterTenSecondsMph = [Math]::Round($reverseCar.Velocity * 2.236936, 2)
}
$results | ConvertTo-Json
Assert-Result ($null -ne $zeroToSixty -and $zeroToSixty -ge 3.2 -and $zeroToSixty -le 4.0) '0-60 should stay in the Redeye mid-three-second range'
Assert-Result ($terminalMph -ge 202 -and $maxSpeed -le 203.1) 'full throttle should achieve but not exceed the 203mph reference cap'
Assert-Result ($minimumShiftGap -ge .39) 'gearbox must not hunt faster than its shift cooldown'
Assert-Result ($stopSeconds -gt 1 -and $stopSeconds -lt 4) '60mph braking must bring the car to rest promptly'
Assert-Result ($reverseCar.Velocity -lt -5 -and $reverseCar.Velocity -ge -10.1) 'held brake must transition to usable limited reverse'
Write-Output 'PASS: production drivetrain acceleration, cap, shifts, braking and reverse.'
