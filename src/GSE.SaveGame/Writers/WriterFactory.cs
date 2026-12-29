namespace GSE.SaveGame.Writers
{
    public static class WriterFactory
    {
        public static void Save(
            Primitives.SaveGame saveGame,
            string? destinationPath = null,
            IProgress<double>? progress = null,
            bool resetModifiedFlags = true)
        {
            ISaveGameWriter writer = saveGame.Format == Primitives.SaveArchiveFormat.GenericAscii
                ? new SaveDatWriter()
                : new GenericAsciiWriter();

            writer.Save(saveGame, destinationPath, progress, resetModifiedFlags);
        }
    }
}
