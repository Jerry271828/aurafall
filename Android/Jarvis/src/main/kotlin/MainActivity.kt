package local.aurafall.phone

import android.Manifest
import android.content.Intent
import android.os.Build
import android.os.Bundle
import androidx.compose.material3.*
import androidx.compose.ui.res.stringResource
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue

class MainActivity : ComponentActivity() {
    private var link by mutableStateOf("")
    private var previous by mutableStateOf<String?>(null)
    private var wantsHeadset = false

    /** Whatever the answer: without the microphone, typing still works. */
    private val permissions = registerForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) {
        if (phone.visible && phone.ui.value.macName != null) {
            if (wantsHeadset && phone.canRecord) TalkService.start(this)
            else if (!phone.canRecord) phone.press()
        }
        wantsHeadset = false
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        previous = phone.pending?.name
        if (savedInstanceState == null) read(intent) else link = savedInstanceState.getString(LINK).orEmpty()
        setContent {
            val ui by phone.ui.collectAsState()
            AurafallTheme {
                if (previous != null) {
                    fun decide(ok: Boolean) { phone.decidePrevious(ok); previous = null }
                    AlertDialog(onDismissRequest = { finish() },
                        title = { Text(previous.orEmpty()) }, text = { Text(stringResource(R.string.disclosure)) },
                        confirmButton = { TextButton({ decide(true) }) { Text(stringResource(R.string.agree_connect)) } },
                        dismissButton = { TextButton({ decide(false) }) { Text(stringResource(R.string.remove)) } })
                } else Aurafall(ui, phone, link, onLink = { link = it }, onPaired = { link = ""; phone.connect() }, onHeadset = { askThenStart(true) },
                    onTalk = { if (phone.canRecord) phone.press() else askThenStart(false) }, onTurnOff = {
                    TalkService.turnOff(this)
                    finish()
                })
            }
        }
    }

    override fun onSaveInstanceState(outState: Bundle) {
        super.onSaveInstanceState(outState)
        outState.putString(LINK, link)
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        read(intent)
    }

    override fun onStart() {
        super.onStart()
        phone.visible = true
        phone.connect()
    }

    override fun onStop() {
        phone.visible = false
        if (!phone.headsetSession && !isChangingConfigurations) phone.disconnect()
        super.onStop()
    }

    /** A link only fills in the field: any web page can open one, so connecting takes a tap. */
    private fun read(intent: Intent) {
        val text = if (intent.action == Intent.ACTION_SEND) intent.getCharSequenceExtra(Intent.EXTRA_TEXT)?.toString() else intent.dataString
        if (text != null && PairingLink.find(text)?.let(phone::isUsed) != true) link = text
    }

    private fun askThenStart(headset: Boolean) {
        wantsHeadset = headset
        permissions.launch(listOfNotNull(Manifest.permission.RECORD_AUDIO,
            if (headset && Build.VERSION.SDK_INT >= 33) Manifest.permission.POST_NOTIFICATIONS else null).toTypedArray())
    }


    private companion object { const val LINK = "link" }
}
