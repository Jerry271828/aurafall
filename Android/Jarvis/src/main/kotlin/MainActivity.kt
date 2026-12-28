package local.aurafall.phone

import android.Manifest
import android.content.Intent
import android.os.Build
import android.os.Bundle
import android.util.Log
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

    /** Whatever the answer: the connection stays, only without a notification to see it by. */
    private val notifications = registerForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) { }

    /** Off the screen too, unless the user has turned that off. */
    private fun stay() {
        if (!phone.staysConnected || phone.pending != null || phone.ui.value.macName == null || phone.isKept) return
        try { TalkService.start(this, TalkService.STAY) } catch (e: IllegalStateException) { Log.w("Aurafall", "Can't stay connected", e) }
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
                    fun decide(ok: Boolean) { phone.decidePrevious(ok); previous = null; stay() }
                    AlertDialog(onDismissRequest = { finish() },
                        title = { Text(previous.orEmpty()) }, text = { Text(stringResource(R.string.disclosure)) },
                        confirmButton = { TextButton({ decide(true) }) { Text(stringResource(R.string.agree_connect)) } },
                        dismissButton = { TextButton({ decide(false) }) { Text(stringResource(R.string.remove)) } })
                } else Aurafall(ui, phone, link, onLink = { link = it }, onPaired = {
                    link = ""
                    phone.connect()
                    stay()
                    val wanted = listOfNotNull(
                        if (phone.staysConnected && Build.VERSION.SDK_INT >= 33) Manifest.permission.POST_NOTIFICATIONS else null,
                        if (Build.VERSION.SDK_INT >= 37) Manifest.permission.ACCESS_LOCAL_NETWORK else null)
                    if (wanted.isNotEmpty()) notifications.launch(wanted.toTypedArray())
                }, onStay = { on ->
                    phone.staysConnected = on
                    if (on) stay() else if (!phone.headsetSession) TalkService.turnOff(this)
                }, onHeadset = { askThenStart(true) },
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
        stay()
    }

    override fun onStop() {
        phone.visible = false
        if (!phone.isKept && !isChangingConfigurations) phone.disconnect()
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
