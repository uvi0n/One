namespace DynamicIsland.Services;

/// <summary>
/// Critically-ish damped spring. Gives the island its soft, "liquid" morph:
/// it overshoots a touch and settles, instead of a stiff linear tween.
/// </summary>
public sealed class Spring
{
    public double Value;
    public double Velocity;
    public double Target;
    public double Stiffness = 300;
    public double Damping = 26;

    public Spring(double value)
    {
        Value = Target = value;
    }

    public bool IsSettled => Math.Abs(Target - Value) < 0.15 && Math.Abs(Velocity) < 0.5;

    public void Step(double dt)
    {
        // semi-implicit Euler in small sub-steps for stability
        int n = Math.Max(1, (int)Math.Ceiling(dt / 0.004));
        double h = dt / n;
        for (int i = 0; i < n; i++)
        {
            double force = Stiffness * (Target - Value) - Damping * Velocity;
            Velocity += force * h;
            Value += Velocity * h;
        }
        if (IsSettled)
        {
            Value = Target;
            Velocity = 0;
        }
    }

    // Exact critically damped integration for window dimensions; bound carried velocity at a retarget
    // so a rapid reversal cannot produce a transient overshoot or a wrong-direction step.
    public void StepMonotonic(double dt)
    {
        if (dt <= 0 || !double.IsFinite(dt) || Stiffness <= 0 || !double.IsFinite(Stiffness)) return;

        double gap = Target - Value;
        if (gap == 0) { Velocity = 0; return; }
        double sign = Math.Sign(gap), distance = Math.Abs(gap), omega = Math.Sqrt(Stiffness);
        double speed = Math.Clamp(sign * Velocity, 0, omega * distance);
        double a = omega * distance - speed;
        double decay = Math.Exp(-omega * dt);
        double nextDistance = (distance + a * dt) * decay;
        Value = Target - sign * Math.Min(distance, nextDistance);
        Velocity = sign * (speed + omega * a * dt) * decay;
        if (IsSettled) Snap(Target);
    }

    public void Snap(double value)
    {
        Value = Target = value;
        Velocity = 0;
    }
}
