namespace Engine.Physics.Grains;

public sealed partial class RiceGrainWorld
{
    private bool adaptiveInitialGridValid;
    private int adaptiveInitialGridRevision;
    // Private diagnostics only: a Load starts cold without changing accepted
    // statistics or any public work record for the same subsequent trajectory.
#pragma warning disable CS0414 // Read through reflection by the focused probes.
    private bool adaptiveInitialGridReusedThisTrial;
#pragma warning restore CS0414

    private bool BeginAdaptiveInitialGrid()
    {
        bool valid = adaptiveInitialGridValid;
        adaptiveInitialGridValid = adaptiveInitialGridReusedThisTrial = false;
        if (!valid || adaptiveInitialGridRevision != pairRevision) return false;
        // The accepted positions are immutable through the public API. Check
        // the exact input as well so a changed origin can never certify a hit.
        for (int i = 0; i < Count; i++)
            if (position[i] != pairOrigin[i]) return false;
        return true;
    }

    private void BuildAdaptiveInitialGrid(bool reuse)
    {
        if (!reuse) { BuildPairs(candidatePosition); return; }
        // The retained final static grid succeeded on these exact positions.
        // Preserve its full ordered roster and the old successful-build revision.
        // BeginPersistentContacts/SphereTickPreparation do not touch that roster.
        pairRevision = unchecked(pairRevision + 1);
        adaptiveInitialGridReusedThisTrial = true;
    }

    private void SealAdaptiveInitialGrid()
    {
        adaptiveInitialGridValid = false;
        // Called only after the accepted StepPersistent commit. Its terminal
        // BuildPairs succeeded before the fresh residual and any repair. All
        // subsequent candidate rebuilds there are static as well; no swept
        // roster may be sealed. sphereStaticCoverage is not this authority.
        if (sphereSweptPairs) return;
        for (int i = 0; i < Count; i++)
            if (candidatePosition[i] != pairOrigin[i]) return;
        adaptiveInitialGridRevision = pairRevision;
        adaptiveInitialGridValid = true;
    }
}
