package local.aurafall.phone

import android.content.Context
import java.util.Locale
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.asStateFlow

/** The languages the Mac understands and answers in. English is what it assumes when nobody says otherwise. */
enum class Lang(val code: String) {
    ZH("zh"), EN("en");

    val isChinese get() = this == ZH
    val next get() = entries[(ordinal + 1) % entries.size]

    companion object {
        fun of(code: String?) = if (code == "zh" || code == "yue") ZH else EN
        fun of(locale: Locale) = of(locale.language)

        /** For messages the Mac sent without a language code. */
        fun written(text: String) =
            if (text.any { Character.UnicodeScript.of(it.code) == Character.UnicodeScript.HAN }) ZH else EN
    }
}

/** The language the user speaks. Until they choose, it's the phone's. */
class SpokenLanguage(context: Context) {
    private val prefs = context.getSharedPreferences("language", Context.MODE_PRIVATE)
    private val saved = prefs.getString("spoken", null)
    private val chosen = MutableStateFlow(saved?.let(Lang::of) ?: Lang.of(Locale.getDefault()))
    val flow = chosen.asStateFlow()

    private val auto = MutableStateFlow(saved == "yue" || prefs.getBoolean("auto", true))

    init {
        if (saved == "yue") prefs.edit().putString("spoken", Lang.ZH.code).putBoolean("auto", true).apply()
    }

    /** The Mac works out which language it is, if it can. [flow] is then the last one spoken. */
    val isAuto = auto.asStateFlow()

    /** For a Mac that has to be told each time. Another one will work it out by itself again. */
    fun speak(lang: Lang) {
        prefs.edit().putString("spoken", lang.code).apply()
        chosen.value = lang
    }

    /** From now on, on any Mac. Null leaves it to the Mac. */
    fun choose(lang: Lang?) {
        prefs.edit().putBoolean("auto", lang == null).apply { if (lang != null) putString("spoken", lang.code) }.apply()
        auto.value = lang == null
        if (lang != null) chosen.value = lang
    }

    /** What the Mac answered in tells what was spoken. */
    fun heard(lang: Lang) { if (auto.value) chosen.value = lang }
}

/** On the switch, spoken by TalkBack, and on the notification's button. */
val Lang.short get() = when (this) { Lang.ZH -> "普"; Lang.EN -> "EN" }
val Lang.title get() = when (this) { Lang.ZH -> R.string.chinese; Lang.EN -> R.string.english }
val Lang.speak get() = when (this) { Lang.ZH -> R.string.speak_chinese; Lang.EN -> R.string.speak_english }
