package app.jotter.core

/**
 * Which provider transcribes, which one writes the titles, and the model chosen for each provider (none = its default).
 * Stored as plain values. Up to 1.2.0 there was one provider for both tasks and one model per task: such settings go on working
 * the same way, with that provider for both and the models as choices for it.
 */
data class CloudChoice(
    val provider: ApiProvider = ApiProvider.GROQ,
    val textProvider: ApiProvider = ApiProvider.GROQ,
    val transcribeModels: Map<ApiProvider, String> = emptyMap(),
    val textModels: Map<ApiProvider, String> = emptyMap(),
) {
    /** What to store; null = remove that value. */
    fun write(): Map<String, String?> = buildMap {
        put(PROVIDER, provider.id)
        put(TEXT_PROVIDER, textProvider.id)
        put(TRANSCRIBE_MODEL, null)
        put(TEXT_MODEL, null)
        for (p in ApiProvider.entries) {
            put(TRANSCRIBE_MODEL + "_" + p.id, transcribeModels[p]?.ifBlank { null })
            put(TEXT_MODEL + "_" + p.id, textModels[p]?.ifBlank { null })
        }
    }

    companion object {
        private const val PROVIDER = "provider"
        private const val TEXT_PROVIDER = "textProvider"
        private const val TRANSCRIBE_MODEL = "transcribeModel"
        private const val TEXT_MODEL = "textModel"

        fun read(get: (String) -> String?): CloudChoice {
            val provider = ApiProvider.fromId(get(PROVIDER).orEmpty()).takeIf { it.transcribes } ?: ApiProvider.GROQ
            val textProvider = get(TEXT_PROVIDER)?.let { ApiProvider.fromId(it) } ?: provider
            // A model without a provider in its name is from the time of one provider.
            fun models(name: String) = buildMap {
                for (p in ApiProvider.entries) {
                    val model = get(name + "_" + p.id) ?: if (p == provider) get(name) else null
                    if (!model.isNullOrBlank()) put(p, model)
                }
            }
            return CloudChoice(provider, textProvider.takeIf { it.texts } ?: ApiProvider.GROQ, models(TRANSCRIBE_MODEL), models(TEXT_MODEL))
        }
    }
}
