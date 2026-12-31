package app.jotter.core

/**
 * The entries in which the app remembers what it measured about recordings (thumps, loudness, silence): one per version of a
 * recording ([AudioWork.version]) that leads to the digest of its audio, and one per digest with the numbers. So a renamed
 * recording, and the same audio under another name, are not decoded again.
 */
object MeasuredAudio {
    /** Raised whenever the measuring rules (thumps, loudness, silence) change, so older results are not used any more. */
    private const val MEASURING = 3
    private const val VERSION = "s|"
    private const val NUMBERS = "a$MEASURING|"

    fun versionKey(version: String) = VERSION + version

    fun numbersKey(digest: String, declick: Boolean) = "$NUMBERS${digest.uppercase()}|${if (declick) 1 else 0}"

    /**
     * What has to change in [saved] now that the folder holds the recordings with these [versions]: a new value, or null for an
     * entry that goes. Entries of recordings that are gone, were edited or replaced, or were measured by older rules go.
     */
    fun tidy(saved: Map<String, *>, versions: Collection<String>): Map<String, String?> {
        val current = versions.mapTo(HashSet(), ::versionKey)
        val changes = HashMap<String, String?>()
        val digests = HashSet<String>()
        for ((key, value) in saved) {
            if (!key.startsWith(VERSION)) continue
            val digest = value as? String
            if (key in current && digest != null) { digests += digest.uppercase(); continue }
            changes[key] = null
            // Earlier versions: the key had the name of the file in it ("[folder/]name|size|time"), and a renamed recording lost its entry.
            val parts = key.split('|')
            if (parts.size < 4 || digest == null) continue
            val size = parts[parts.size - 2].toLongOrNull() ?: continue
            val modified = parts.last().toLongOrNull() ?: continue
            val now = AudioWork.version("m4a", size, modified)?.let(::versionKey) ?: continue
            if (now in current && now !in saved) { changes[now] = digest; digests += digest.uppercase() }
        }
        for (key in saved.keys) {
            if (key.startsWith(VERSION)) continue
            if (!key.startsWith(NUMBERS) || key.removePrefix(NUMBERS).substringBefore('|') !in digests) changes[key] = null
        }
        return changes
    }
}
