namespace FirstPerson.Levels
{
    // An optional adapter transfers player state without making the loader depend on inventory or saving.
    public interface IAreaTransitionState
    {
        string CaptureTravelState();
        void RestoreTravelState(string state);
    }
}
