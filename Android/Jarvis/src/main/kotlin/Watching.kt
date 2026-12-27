package local.aurafall.phone

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.os.Build
import android.view.WindowManager
import androidx.activity.compose.BackHandler
import androidx.activity.compose.LocalActivity
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.gestures.detectTransformGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.PointerEventPass
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.layout.onSizeChanged
import androidx.compose.ui.platform.LocalResources
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.toSize
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.repeatOnLifecycle
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.withContext

/** Where the picture is, in a frame of [frame] that it fills without distortion at [scale] 1. */
data class Zoom(val scale: Float = 1f, val offset: Offset = Offset.Zero) {
    /** Zooms around [at], measured from the middle of the frame, and moves by [pan]. The picture never leaves a gap that it could fill. */
    fun by(factor: Float, at: Offset, pan: Offset, frame: Size, picture: Size): Zoom {
        val new = (scale * factor).coerceIn(1f, MOST)
        val moved = at - (at - offset) * (new / scale) + pan
        val fit = minOf(frame.width / picture.width, frame.height / picture.height)
        val x = ((picture.width * fit * new - frame.width) / 2).coerceAtLeast(0f)
        val y = ((picture.height * fit * new - frame.height) / 2).coerceAtLeast(0f)
        return Zoom(new, Offset(moved.x.coerceIn(-x, x), moved.y.coerceIn(-y, y)))
    }
    companion object { const val MOST = 6f; const val DOUBLE_TAP = 2.5f }
}

/** The Mac's screen as it changes, for as long as this is open and the phone is in use. Nothing of it is stored. */
@Composable
fun Watching(ui: Ui, phone: Phone, onTalk: () -> Unit, onBack: () -> Unit) {
    var picture by remember { mutableStateOf<Bitmap?>(null) }
    var why by remember { mutableStateOf<String?>(null) }
    var isOver by remember { mutableStateOf(false) }
    var round by remember { mutableIntStateOf(0) }
    var touchedAt by remember { mutableIntStateOf(0) }
    var showsControls by remember { mutableStateOf(true) }
    val pausedText = stringResource(R.string.still_watching)
    val lifecycle = LocalLifecycleOwner.current.lifecycle
    BackHandler(onBack = onBack)
    KeepPrivate()

    LaunchedEffect(round) {
        lifecycle.repeatOnLifecycle(Lifecycle.State.STARTED) {
            try {
                phone.watch().collect { new ->
                    new.picture?.let { file ->
                        withContext(Dispatchers.Default) { BitmapFactory.decodeByteArray(file.file, 0, file.file.size) }?.let { picture = it }
                    }
                    why = new.why
                    isOver = new.isOver
                }
            } finally { if (!isOver) picture = null }   // the app was left or the phone locked: nobody finds the picture here later
        }
    }
    LaunchedEffect(touchedAt, round) {   // somebody put the phone down
        delay(UNTOUCHED_MS)
        why = pausedText
        isOver = true
    }
    if (isOver) LaunchedEffect(Unit) { picture = null }

    Box(Modifier.fillMaxSize().background(Color.Black).pointerInput(Unit) {
        awaitPointerEventScope { while (true) { awaitPointerEvent(PointerEventPass.Initial); if (!isOver) touchedAt++ } }
    }) {
        val shown = picture
        val glass = rememberGlass()
        Box(Modifier.fillMaxSize().then(glass.behind).background(Color.Black)) {
            if (shown != null && !isOver) Screenshot(shown, stringResource(R.string.screen_of, ui.macName.orEmpty())) { showsControls = !showsControls }
        }
        Column(Modifier.align(Alignment.Center).padding(32.dp).widthIn(max = 420.dp), Arrangement.spacedBy(20.dp), Alignment.CenterHorizontally) {
            val text = why ?: if (shown == null) stringResource(R.string.screen_coming) else null
            if (why == null && shown == null) CircularProgressIndicator(color = Color.White)
            text?.let {
                Text(it, Modifier.glass(glass, RoundedCornerShape(22.dp), tint = 0.55f).padding(18.dp, 13.dp).semantics { liveRegion = LiveRegionMode.Polite },
                    color = Color.White, textAlign = TextAlign.Center, style = MaterialTheme.typography.titleMedium)
            }
            if (isOver) Button({ isOver = false; why = null; round++ }) { Text(stringResource(R.string.look_again)) }
        }
        Column(Modifier.fillMaxSize().safeDrawingPadding(), Arrangement.SpaceBetween, Alignment.CenterHorizontally) {
            Row(Modifier.fillMaxWidth().padding(12.dp), verticalAlignment = Alignment.CenterVertically) {
                if (showsControls || shown == null) RoundGlass(glass, 48, R.drawable.ic_back, stringResource(R.string.back), onBack)
            }
            Column(Modifier.fillMaxWidth().padding(bottom = 8.dp), Arrangement.spacedBy(10.dp), Alignment.CenterHorizontally) {
                // A question that waits for a yes is always there, whatever is hidden.
                ui.state?.confirm?.let { Question(glass, it, ui.state.lang, phone) }
                if (showsControls || ui.isListening) Controls(glass, ui, phone, onTalk)
            }
        }
    }
}

@Composable
private fun Controls(glass: Glass, ui: Ui, phone: Phone, onTalk: () -> Unit) {
    val spoken by phone.language.collectAsState()
    val texts = LocalResources.current
    Text(ui.notice ?: ui.status { texts.getString(it, BuildConfig.NAME) }, Modifier.widthIn(max = 420.dp).padding(horizontal = 16.dp).glass(glass, RoundedCornerShape(18.dp)).padding(14.dp, 7.dp),
        color = Color.White, maxLines = 2, overflow = TextOverflow.Ellipsis, style = MaterialTheme.typography.bodyMedium)
    Row(verticalAlignment = Alignment.CenterVertically) {
        val choose = stringResource(R.string.language) + ": " + stringResource(spoken.title)
        val isAuto by phone.isLanguageAuto.collectAsState()
        if (isAuto) Box(Modifier.size(52.dp)) else Box(Modifier.size(52.dp).glass(glass, CircleShape).clickable(role = Role.Button) { phone.speak(spoken.next) }.semantics { contentDescription = choose }, Alignment.Center) {
            Text(spoken.short, Modifier.clearAndSetSemantics {}, color = Color.White, fontWeight = FontWeight.SemiBold, maxLines = 1, softWrap = false, style = MaterialTheme.typography.titleMedium)
        }
        TalkButton(ui, phone, 76, onTalk, face = Modifier.glass(glass, CircleShape, color = if (ui.isListening) MaterialTheme.colorScheme.primary else null))
        Box(Modifier.size(52.dp)) { if (ui.canStop) RoundGlass(glass, 52, R.drawable.ic_stop, stringResource(R.string.stop_everything), phone::stop) }
    }
}

/** What waits for a yes. Its buttons are solid, as they have to be read on anything. */
@Composable
private fun Question(glass: Glass, confirm: Confirm, lang: Lang, phone: Phone) = Column(
    Modifier.widthIn(max = 520.dp).fillMaxWidth().padding(horizontal = 16.dp).glass(glass, RoundedCornerShape(28.dp), tint = 0.55f).padding(20.dp), Arrangement.spacedBy(16.dp),
) {
    Text(Narrator.question(confirm, lang), Modifier.heightIn(max = 180.dp).verticalScroll(rememberScrollState()), color = Color.White, style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.SemiBold)
    Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
        Button({ phone.decide(confirm, false) }, Modifier.weight(1f).heightIn(min = 54.dp), colors = ButtonDefaults.buttonColors(Color(0xFFF3E7E1), Color(0xFF241A16))) { Text(stringResource(R.string.no), style = MaterialTheme.typography.titleMedium) }
        Button({ phone.decide(confirm, true) }, Modifier.weight(1f).heightIn(min = 54.dp)) { Text(stringResource(R.string.yes), style = MaterialTheme.typography.titleMedium) }
    }
}

@Composable
private fun RoundGlass(glass: Glass, size: Int, icon: Int, title: String, onClick: () -> Unit) =
    Box(Modifier.size(size.dp).glass(glass, CircleShape).clickable(onClickLabel = title, role = Role.Button, onClick = onClick), Alignment.Center) {
        Icon(painterResource(icon), title, Modifier.size((size * 0.46f).dp), tint = Color.White)
    }

@Composable
private fun Screenshot(picture: Bitmap, title: String, onTap: () -> Unit) {
    var zoom by remember { mutableStateOf(Zoom()) }
    var frame by remember { mutableStateOf(Size.Zero) }
    val size = Size(picture.width.toFloat(), picture.height.toFloat())
    Box(Modifier.fillMaxSize().clipToBounds().onSizeChanged { frame = it.toSize(); zoom = zoom.by(1f, Offset.Zero, Offset.Zero, frame, size) }
        .pointerInput(size) { detectTransformGestures { at, pan, factor, _ -> zoom = zoom.by(factor, at - Offset(frame.width / 2, frame.height / 2), pan, frame, size) } }
        .pointerInput(size) {
            detectTapGestures(onTap = { onTap() }, onDoubleTap = { at ->
                zoom = if (zoom.scale > 1.05f) Zoom() else zoom.by(Zoom.DOUBLE_TAP, at - Offset(frame.width / 2, frame.height / 2), Offset.Zero, frame, size)
            })
        }) {
        Image(picture.asImageBitmap(), title, Modifier.fillMaxSize().graphicsLayer(zoom.scale, zoom.scale, translationX = zoom.offset.x, translationY = zoom.offset.y), contentScale = ContentScale.Fit)
    }
}

/** The phone stays on, and the list of recent apps doesn't show the Mac's screen. */
@Composable
private fun KeepPrivate() {
    val view = LocalView.current
    val activity = LocalActivity.current
    DisposableEffect(Unit) {
        view.keepScreenOn = true
        if (Build.VERSION.SDK_INT >= 33) activity?.setRecentsScreenshotEnabled(false) else activity?.window?.addFlags(WindowManager.LayoutParams.FLAG_SECURE)
        onDispose {
            view.keepScreenOn = false
            if (Build.VERSION.SDK_INT >= 33) activity?.setRecentsScreenshotEnabled(true) else activity?.window?.clearFlags(WindowManager.LayoutParams.FLAG_SECURE)
        }
    }
}

private const val UNTOUCHED_MS = 600_000L
