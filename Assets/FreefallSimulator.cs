using UnityEngine;
using TMPro;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using Sirenix.OdinInspector;

/// <summary>
/// Free Fall Simulator — no Rigidbody, fully manual physics.
/// Freefall = object subject only to gravity. Supports upward initial velocity.
/// 
/// Configure everything via the Inspector. Text objects are optional —
/// all measurements are always logged to the Console regardless.
/// 
/// If you're reading this: you're either curious about how the code works, want to 
/// modify it for some reason, or just questioning why I'm drunk before 8pm.
/// If you change something, document it. We don't want things to break for no reason
/// and have no clue why now, do we? If you need my help with anything, ask, and you
/// may be lucky enough to find me sober enough to explain it. Cheers!
/// </summary>
public class FreefallSimulator : MonoBehaviour
{
    // ── Data Structure ────────────────────────────────────────────────────────
    // One snapshot is recorded per second.

    private struct SimulationSnapshot
    {
        public float Time;
        public float Position;  // Y position at this second
        public float Velocity;  // velocity at this second
        public float StepDelta; // distance moved since the last snapshot
    }

    // ── PHYSICS PARAMETERS ────────────────────────────────────────────────────

    [FoldoutGroup("Physics Parameters")]
    [Tooltip("The object to simulate. Its Y position will be updated each frame.")]
    [SerializeField] private Transform FallingObject;

    [FoldoutGroup("Physics Parameters")]
    [Tooltip("Gravitational acceleration in m/s². Positive = pulls downward. Earth = 9.81")]
    [SerializeField] private float Gravity = 9.81f;

    [FoldoutGroup("Physics Parameters")]
    [Tooltip("Starting Y velocity in m/s. Positive = upward launch. Zero = drop from rest.")]
    [SerializeField] private float InitialVelocity = 0f;

    // ── SIMULATION SETTINGS ───────────────────────────────────────────────────

    [FoldoutGroup("Simulation Settings")]
    [Tooltip("If true, the simulation starts automatically when the scene plays.")]
    [SerializeField] private bool AutoStart = true;

    [FoldoutGroup("Simulation Settings")]
    [Tooltip("If true, the simulation restarts automatically once it ends.")]
    [SerializeField] private bool LoopSimulation = true;

    [FoldoutGroup("Simulation Settings")]
    [Tooltip("Stop the simulation when the object's Y position reaches this value.")]
    [SerializeField] private bool UseGroundLevel = true;
    [FoldoutGroup("Simulation Settings"), ShowIf("UseGroundLevel"), HideLabel]
    [SerializeField] private float GroundLevel;

    [FoldoutGroup("Simulation Settings")]
    [Tooltip("Stop the simulation after this many seconds.")]
    [SerializeField] private bool UseSimulationDuration = true;
    [FoldoutGroup("Simulation Settings"), ShowIf("UseSimulationDuration"), HideLabel]
    [SerializeField] private float SimulationDuration;

    // NOTE: In the case that both UseSimulationDuration and UseGroundLevel are not true, the simulation will run indefinitely
    // causing the object to accelerate to the speed of light, and perhaps even beyond, traveling back in time to run
    // a train over your mom, which would then result in your birth.
    // You would not want to be the child of a GameObject now, would you?

    // ── MEASUREMENT SETTINGS ──────────────────────────────────────────────────
    // All measurements are logged to the Console every second.
    // Text objects are optional — leave them unassigned if you don't need on-screen display.

    [FoldoutGroup("Measurements")]
    [Tooltip("Log the Y distance moved since the last measurement each second.")]
    [SerializeField] private bool MeasureSteps = true;
    [FoldoutGroup("Measurements"), ShowIf("MeasureSteps"), HideLabel]
    [SerializeField] private TextMeshPro MeasureStepsText;

    [FoldoutGroup("Measurements")]
    [Tooltip("Log the current velocity each second.")]
    [SerializeField] private bool MeasureVelocity = true;
    [FoldoutGroup("Measurements"), ShowIf("MeasureVelocity"), HideLabel]
    [SerializeField] private TextMeshPro MeasureVelocityText;

    [FoldoutGroup("Measurements")]
    [Tooltip("Log the current Y position (distance from origin) each second.")]
    [SerializeField] private bool MeasureDistance = true;
    [FoldoutGroup("Measurements"), ShowIf("MeasureDistance"), HideLabel]
    [SerializeField] private TextMeshPro MeasureDistanceText;

    [FoldoutGroup("Measurements")]
    [Tooltip("Log the elapsed simulation time each second.")]
    [SerializeField] private bool MeasureTime = true;
    [FoldoutGroup("Measurements"), ShowIf("MeasureTime"), HideLabel]
    [SerializeField] private TextMeshPro MeasureTimeText;

    [FoldoutGroup("Measurements")]
    [Tooltip("Track and display the highest Y point reached during the simulation.")]
    [SerializeField] private bool MeasureHighestPoint = true;
    [FoldoutGroup("Measurements"), ShowIf("MeasureHighestPoint"), HideLabel]
    [SerializeField] private TextMeshPro MeasureHighestPointText;

    [FoldoutGroup("Measurements")]
    [Tooltip("Track and display the lowest Y point reached during the simulation.")]
    [SerializeField] private bool MeasureLowestPoint = true;
    [FoldoutGroup("Measurements"), ShowIf("MeasureLowestPoint"), HideLabel]
    [SerializeField] private TextMeshPro MeasureLowestPointText;

    [FoldoutGroup("Measurements")]
    [Tooltip("Print a full simulation table to the Console when the simulation ends.")]
    [SerializeField] private bool ShowFinalStatistics = true;

    // ── RUNTIME VARIABLES ─────────────────────────────────────────────────────

    private float _currentVelocity;
    private float _currentPosition;
    private float _elapsedTime;
    private bool  _isRunning;

    // Peak tracking — updated every frame in Tick() for accuracy
    private float _highestPoint;
    private float _lowestPoint;

    // Used by the coroutine to calculate step delta each second
    private float _previousPosition;

    // Used by the tick to calculate step delta each second
    private float _nextMeasurementTime = 1f;

    // One entry per second — used to build the final statistics table
    private List<SimulationSnapshot> _snapshots = new List<SimulationSnapshot>();

    // ── UNITY MESSAGES ────────────────────────────────────────────────────────

    private void Start()
    {
        // Start the simulation automatically
        if (AutoStart) StartSimulation();
    }

    private void Update()
    {
        // Don't do anything if the simulation isn't running
        if (!_isRunning) return;

        // Check if the simulation should stop
        if (GroundLevelReached() || MaxDurationReached())
        {
            StopSimulation();
            if (LoopSimulation) StartCoroutine(WaitForNextSimulation()); // Simulation Looping
            return;
        }

        // Tick the simulation
        Tick();
    }

    // ── SIMULATION CONTROL ────────────────────────────────────────────────────

    public void StartSimulation()
    {
        ResetSimulation();
        _isRunning = true;
    }

    private void StopSimulation()
    {
        _isRunning = false;
        StopAllCoroutines();
        if (ShowFinalStatistics) DisplayFinalStatistics();
    }

    private void ResetSimulation()
    {
        _currentVelocity  = InitialVelocity;
        _currentPosition  = 0f;
        _elapsedTime      = 0f;
        _highestPoint     = 0f;
        _lowestPoint      = 0f;
        _previousPosition = 0f;
        _nextMeasurementTime = 1f;

        _snapshots.Clear();

        FallingObject.position = new Vector3(
            FallingObject.position.x, _currentPosition, FallingObject.position.z);
    }

    private IEnumerator WaitForNextSimulation()
    {
        yield return new WaitForSeconds(3f);
        StartSimulation();
    }

    // ── PHYSICS ───────────────────────────────────────────────────────────────

    private void Tick()
    {
        _elapsedTime += Time.deltaTime;
        _currentVelocity = InitialVelocity - (Gravity * _elapsedTime);
        _currentPosition = (InitialVelocity * _elapsedTime) - (0.5f * Gravity * _elapsedTime * _elapsedTime);

        FallingObject.position = new Vector3(
            FallingObject.position.x, _currentPosition, FallingObject.position.z);

        // Peak tracking
        if (MeasureHighestPoint && _currentPosition > _highestPoint)
        {
            _highestPoint = _currentPosition;
            if (MeasureHighestPointText != null)
                MeasureHighestPointText.text = $"Highest: {_highestPoint:F2} m";
        }
        if (MeasureLowestPoint && _currentPosition < _lowestPoint)
        {
            _lowestPoint = _currentPosition;
            if (MeasureLowestPointText != null)
                MeasureLowestPointText.text = $"Lowest: {_lowestPoint:F2} m";
        }

        if (_elapsedTime >= _nextMeasurementTime)
        {
            TakeMeasurement(_nextMeasurementTime); // exact whole second, not _elapsedTime
            _nextMeasurementTime += 1f;
        }
    }

    // ── MEASUREMENT COROUTINE ─────────────────────────────────────────────────

    // This coroutine measures the falling object's position every second
    private void TakeMeasurement(float exactTime)
    {
        // Recompute at the exact second boundary — not wherever _elapsedTime landed
        float exactPosition = (InitialVelocity * exactTime) - (0.5f * Gravity * exactTime * exactTime);
        float exactVelocity = InitialVelocity - (Gravity * exactTime);
        float stepDelta     = Mathf.Abs(exactPosition - _previousPosition);

        _snapshots.Add(new SimulationSnapshot
        {
            Time      = exactTime,
            Position  = exactPosition,
            Velocity  = exactVelocity,
            StepDelta = stepDelta
        });

        var log = new StringBuilder($"[T={exactTime:F2}s]");
        if (MeasureSteps)    log.Append($"  Δpos={stepDelta:F3} m");
        if (MeasureVelocity) log.Append($"  vel={exactVelocity:F3} m/s");
        if (MeasureDistance) log.Append($"  pos={exactPosition:F3} m");
        if (MeasureTime)     log.Append($"  t={exactTime:F2} s");
        Debug.Log(log.ToString());

        if (MeasureSteps    && MeasureStepsText    != null) MeasureStepsText.text    = $"Step: {stepDelta:F2} m";
        if (MeasureVelocity && MeasureVelocityText != null) MeasureVelocityText.text = $"Velocity: {exactVelocity:F2} m/s";
        if (MeasureDistance && MeasureDistanceText != null) MeasureDistanceText.text = $"Distance: {exactPosition:F2} m";
        if (MeasureTime     && MeasureTimeText     != null) MeasureTimeText.text     = $"Time: {exactTime:F2} s";

        _previousPosition = exactPosition;
    }

    // ── FINAL STATISTICS TABLE ────────────────────────────────────────────────

    private void DisplayFinalStatistics()
    {
        var sb = new StringBuilder();

        // Build the header row from enabled columns only
        var header = new StringBuilder(" Time (s) │ Position (m)");
        if (MeasureSteps)    header.Append(" │  Step Δ (m)");
        if (MeasureVelocity) header.Append(" │ Velocity m/s");

        string headerStr  = header.ToString();
        string divider    = new string('─', headerStr.Length);

        sb.AppendLine("\n━━━ SIMULATION TABLE ━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━");
        sb.AppendLine(headerStr);
        sb.AppendLine(divider);

        foreach (var s in _snapshots)
        {
            var row = new StringBuilder($" {s.Time,7:F2}  │ {s.Position,11:F3}");
            if (MeasureSteps)    row.Append($" │ {s.StepDelta,11:F3}");
            if (MeasureVelocity) row.Append($" │ {s.Velocity,12:F3}");
            sb.AppendLine(row.ToString());
        }

        sb.AppendLine(divider);

        // Footer summary
        if (MeasureHighestPoint) sb.AppendLine($"  Highest Point : {_highestPoint:F3} m");
        if (MeasureLowestPoint)  sb.AppendLine($"  Lowest Point  : {_lowestPoint:F3} m");
        sb.AppendLine($"  Total Time    : {_elapsedTime:F3} s");
        sb.AppendLine($"  Gravity       : {Gravity} m/s²  |  Initial Velocity: {InitialVelocity} m/s");
        sb.AppendLine("━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━");

        Debug.Log(sb.ToString());
    }

    // ── HELPERS ───────────────────────────────────────────────────────────────

    private bool GroundLevelReached()
    {
        if (UseGroundLevel) return _currentPosition <= GroundLevel;
        return false;
    }

    private bool MaxDurationReached()
    {
        if (UseSimulationDuration) return _elapsedTime >= SimulationDuration;
        return false;
    }
}