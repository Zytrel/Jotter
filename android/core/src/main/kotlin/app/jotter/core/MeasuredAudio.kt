package app.jotter.core

/**
 * The entries in which the app remembers what it measured about recordings (thumps, loudness, silence): one per recording
 * ([AudioWork.recording]) that leads to the digest of its audio, and one per digest with the numbers. So a renamed recording, and
 * the same audio in another file, are not decoded again.
 */
object MeasuredAudio {
    /** Raised whenever the measuring rules (thumps, loudness, silence) change, so older results are not used any more. */
    private const val MEASURING = 3
    private const val RECORDING = "r|"
    private const val NUMBERS = "a$MEASURING|"

    fun recordingKey(recording: String) = RECORDING + recording

    fun numbersKey(digest: String, declick: Boolean) = "$NUMBERS${digest.uppercase()}|${if (declick) 1 else 0}"

    /**
     * The digest of the only recording of this [version] in [saved]: a quick answer without opening the file, for a version that
     * only one recording in the folder has. Null when there is none, or more than one.
     */
    fun likelyDigest(saved: Map<String, *>, version: String): String? =
        saved.entries.filter { it.key.startsWith(RECORDING) && AudioWork.versionOf(it.key.removePrefix(RECORDING)) == version }.singleOrNull()?.value as? String

    /**
     * The entries in [saved] to remove, now that the folder holds recordings with these [versions] (one for each): those of
     * recordings that are gone, were edited or replaced ([AudioWork.gone]), and those of older rules.
     */
    fun obsolete(saved: Map<String, *>, versions: Collection<String>): Set<String> {
        val recordings = saved.keys.filter { it.startsWith(RECORDING) }.map { it.removePrefix(RECORDING) }
        val kept = recordings - AudioWork.gone(recordings, versions)
        val digests = kept.mapNotNullTo(HashSet()) { (saved[recordingKey(it)] as? String)?.uppercase() }
        val keys = kept.mapTo(HashSet(), ::recordingKey)
        return saved.keys.filterTo(HashSet()) {
            it !in keys && !(it.startsWith(NUMBERS) && it.removePrefix(NUMBERS).substringBefore('|') in digests)
        }
    }
}
