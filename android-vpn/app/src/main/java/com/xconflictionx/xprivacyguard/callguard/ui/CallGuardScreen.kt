package com.xconflictionx.xprivacyguard.callguard.ui

import android.Manifest
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.provider.ContactsContract
import android.provider.Settings
import android.widget.Toast
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.List
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Block
import androidx.compose.material.icons.filled.CheckCircle
import androidx.compose.material.icons.filled.ChevronRight
import androidx.compose.material.icons.filled.ContentPaste
import androidx.compose.material.icons.filled.DeleteSweep
import androidx.compose.material.icons.filled.FileUpload
import androidx.compose.material.icons.filled.FolderOpen
import androidx.compose.material.icons.filled.History
import androidx.compose.material.icons.filled.PhoneLocked
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Save
import androidx.compose.material.icons.filled.Shield
import androidx.compose.material.icons.filled.Tune
import androidx.compose.material.icons.filled.VerifiedUser
import androidx.compose.material.icons.filled.Warning
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.RadioButton
import androidx.compose.material3.RadioButtonDefaults
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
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
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.scale
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalClipboardManager
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.AnnotatedString
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.compose.LocalLifecycleOwner
import com.xconflictionx.xprivacyguard.callguard.data.entity.BlacklistEntry
import com.xconflictionx.xprivacyguard.callguard.data.entity.GroupedEnrichedCallLog
import com.xconflictionx.xprivacyguard.callguard.data.entity.PhoneLookupResult
import com.xconflictionx.xprivacyguard.callguard.data.entity.WhitelistEntry
import com.xconflictionx.xprivacyguard.callguard.logic.CallGuardLogLevel
import com.xconflictionx.xprivacyguard.callguard.logic.LocalBackupManager
import java.io.FileOutputStream
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

private enum class CallGuardTab(val title: String, val icon: ImageVector) {
    HISTORY("History", Icons.Default.History),
    LISTS("Lists", Icons.AutoMirrored.Filled.List),
    CONTROLS("Controls", Icons.Default.Tune)
}

@Composable
fun CallGuardScreen(
    viewModel: CallGuardViewModel,
    onRequestCallScreeningRole: () -> Unit,
    onShowBanner: (String) -> Unit
) {
    val context = LocalContext.current
    val lifecycleOwner = LocalLifecycleOwner.current

    val settings by viewModel.settings.collectAsState()
    val perms by viewModel.permissions.collectAsState()
    val groupedLogs by viewModel.groupedCallLogs.collectAsState()
    val blacklistFull by viewModel.blacklistFull.collectAsState()
    val whitelistFull by viewModel.whitelistFull.collectAsState()
    val globalSpamCount by viewModel.globalSpamCount.collectAsState()
    val isSyncing by viewModel.isSyncing.collectAsState()
    val isBackupActive by viewModel.isBackupActive.collectAsState()
    val searchQuery by viewModel.searchQuery.collectAsState()
    val selectedNumberIntel by viewModel.selectedNumberIntel.collectAsState()

    var activeTab by remember { mutableStateOf(CallGuardTab.HISTORY) }
    var showSecuritySheet by remember { mutableStateOf(false) }

    val corePermissionLauncher = rememberLauncherForActivityResult(
        ActivityResultContracts.RequestMultiplePermissions()
    ) {
        viewModel.refreshPermissions()
    }

    val requestCorePermissions: () -> Unit = {
        val list = mutableListOf(
            Manifest.permission.READ_CONTACTS,
            Manifest.permission.READ_PHONE_STATE,
            Manifest.permission.READ_CALL_LOG,
            Manifest.permission.ANSWER_PHONE_CALLS,
            Manifest.permission.READ_PHONE_NUMBERS,
            Manifest.permission.CALL_PHONE
        )
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            list.add(Manifest.permission.POST_NOTIFICATIONS)
        }
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.R) {
            list.add(Manifest.permission.WRITE_EXTERNAL_STORAGE)
            list.add(Manifest.permission.READ_EXTERNAL_STORAGE)
        }
        corePermissionLauncher.launch(list.toTypedArray())
    }

    val requestStoragePermission: () -> Unit = {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            runCatching { context.startActivity(LocalBackupManager.createStoragePermissionIntent(context)) }
        } else {
            corePermissionLauncher.launch(
                arrayOf(
                    Manifest.permission.WRITE_EXTERNAL_STORAGE,
                    Manifest.permission.READ_EXTERNAL_STORAGE
                )
            )
        }
    }

    DisposableEffect(lifecycleOwner) {
        val observer = LifecycleEventObserver { _, event ->
            if (event == Lifecycle.Event.ON_RESUME) {
                viewModel.refreshPermissions()
            }
        }
        lifecycleOwner.lifecycle.addObserver(observer)
        onDispose { lifecycleOwner.lifecycle.removeObserver(observer) }
    }

    LaunchedEffect(Unit) {
        viewModel.uiEvent.collect { event ->
            when (event) {
                is CallGuardUiEvent.ShowMessage -> onShowBanner(event.message)
            }
        }
    }

    val totalBlocked = remember(groupedLogs) { groupedLogs.filter { it.isBlocked }.sumOf { it.count } }
    val totalRules = blacklistFull.size + whitelistFull.size + globalSpamCount

    Column(
        modifier = Modifier
            .fillMaxSize()
            .background(CgBackground)
            .padding(horizontal = 16.dp)
    ) {
        // Hero Call Shield Status Bento Card
        CallGuardHeroCard(
            isPaused = settings.isPaused,
            isScreeningReady = perms.isScreeningReady,
            totalBlocked = totalBlocked,
            totalRules = totalRules,
            globalSpamEnabled = settings.enabledDictionaries.contains("global"),
            isSyncing = isSyncing,
            onTogglePause = { viewModel.togglePause() },
            onOpenSecurityOutlook = { showSecuritySheet = true }
        )

        // Compact inline setup callout if permissions or Call Screening Role are missing
        if (!perms.isScreeningReady) {
            Spacer(modifier = Modifier.height(10.dp))
            CallGuardSetupCallout(
                perms = perms,
                onRequestCorePermissions = requestCorePermissions,
                onRequestRole = onRequestCallScreeningRole
            )
        }

        Spacer(modifier = Modifier.height(12.dp))

        // Segmented Pill Tab Bar
        Surface(
            color = CgSurface,
            shape = RoundedCornerShape(12.dp),
            border = BorderStroke(1.dp, CgBorder),
            modifier = Modifier.fillMaxWidth()
        ) {
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(4.dp),
                horizontalArrangement = Arrangement.spacedBy(4.dp)
            ) {
                CallGuardTab.entries.forEach { tab ->
                    val selected = activeTab == tab
                    Surface(
                        onClick = { activeTab = tab },
                        color = if (selected) CgOrangeContainer else Color.Transparent,
                        shape = RoundedCornerShape(9.dp),
                        border = if (selected) BorderStroke(1.dp, CgOrange.copy(alpha = 0.55f)) else null,
                        modifier = Modifier.weight(1f)
                    ) {
                        Row(
                            modifier = Modifier.padding(vertical = 9.dp, horizontal = 8.dp),
                            horizontalArrangement = Arrangement.Center,
                            verticalAlignment = Alignment.CenterVertically
                        ) {
                            Icon(
                                imageVector = tab.icon,
                                contentDescription = tab.title,
                                tint = if (selected) CgOrangeBright else CgTextSecondary,
                                modifier = Modifier.size(16.dp)
                            )
                            Spacer(modifier = Modifier.width(6.dp))
                            Text(
                                text = tab.title,
                                fontSize = 12.sp,
                                fontWeight = if (selected) FontWeight.Bold else FontWeight.Medium,
                                color = if (selected) CgTextPrimary else CgTextSecondary,
                                maxLines = 1
                            )
                        }
                    }
                }
            }
        }

        Spacer(modifier = Modifier.height(12.dp))

        Box(modifier = Modifier.weight(1f)) {
            when (activeTab) {
                CallGuardTab.HISTORY -> CallGuardHistoryTab(
                    viewModel = viewModel,
                    logs = groupedLogs,
                    searchQuery = searchQuery,
                    selectedNumberIntel = selectedNumberIntel
                )
                CallGuardTab.LISTS -> CallGuardListsTab(
                    viewModel = viewModel,
                    blacklistFull = blacklistFull,
                    whitelistFull = whitelistFull,
                    searchQuery = searchQuery,
                    selectedNumberIntel = selectedNumberIntel
                )
                CallGuardTab.CONTROLS -> CallGuardControlsTab(
                    viewModel = viewModel,
                    perms = perms,
                    isSyncing = isSyncing,
                    isBackupActive = isBackupActive,
                    globalSpamCount = globalSpamCount,
                    onRequestCorePermissions = requestCorePermissions,
                    onRequestRole = onRequestCallScreeningRole,
                    onRequestStorage = requestStoragePermission,
                    onOpenSecurityOutlook = { showSecuritySheet = true }
                )
            }
        }
    }

    if (showSecuritySheet) {
        CallGuardSecuritySheet(
            viewModel = viewModel,
            onDismiss = { showSecuritySheet = false }
        )
    }
}

@Composable
private fun CallGuardHeroCard(
    isPaused: Boolean,
    isScreeningReady: Boolean,
    totalBlocked: Int,
    totalRules: Int,
    globalSpamEnabled: Boolean,
    isSyncing: Boolean,
    onTogglePause: () -> Unit,
    onOpenSecurityOutlook: () -> Unit
) {
    val statusColor = when {
        !isScreeningReady -> CgOrangeBright
        isPaused -> CgError
        else -> CgSuccess
    }
    val statusBg = when {
        !isScreeningReady -> CgOrangeContainer
        isPaused -> CgErrorContainer
        else -> CgSuccessContainer
    }
    val statusLabel = when {
        !isScreeningReady -> "SETUP NEEDED"
        isPaused -> "PAUSED"
        else -> "ACTIVE"
    }

    Card(
        shape = RoundedCornerShape(16.dp),
        colors = CardDefaults.cardColors(containerColor = CgSurface),
        border = BorderStroke(1.dp, statusColor.copy(alpha = 0.35f)),
        modifier = Modifier.fillMaxWidth()
    ) {
        Column(modifier = Modifier.padding(14.dp)) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.SpaceBetween
            ) {
                Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.weight(1f)) {
                    Box(
                        contentAlignment = Alignment.Center,
                        modifier = Modifier
                            .size(40.dp)
                            .clip(RoundedCornerShape(11.dp))
                            .background(statusBg)
                            .border(1.dp, statusColor.copy(alpha = 0.45f), RoundedCornerShape(11.dp))
                    ) {
                        Icon(
                            imageVector = Icons.Default.PhoneLocked,
                            contentDescription = "Call Guard Shield",
                            tint = statusColor,
                            modifier = Modifier.size(21.dp)
                        )
                    }
                    Spacer(modifier = Modifier.width(12.dp))
                    Column {
                        Row(verticalAlignment = Alignment.CenterVertically) {
                            Text(
                                text = "Call Guard Shield",
                                fontSize = 15.sp,
                                fontWeight = FontWeight.Bold,
                                color = CgTextPrimary
                            )
                            Spacer(modifier = Modifier.width(8.dp))
                            Surface(
                                color = statusBg,
                                shape = RoundedCornerShape(999.dp),
                                border = BorderStroke(1.dp, statusColor.copy(alpha = 0.4f))
                            ) {
                                Row(
                                    verticalAlignment = Alignment.CenterVertically,
                                    modifier = Modifier.padding(horizontal = 7.dp, vertical = 2.dp)
                                ) {
                                    Box(
                                        modifier = Modifier
                                            .size(6.dp)
                                            .clip(CircleShape)
                                            .background(statusColor)
                                    )
                                    Spacer(modifier = Modifier.width(5.dp))
                                    Text(
                                        text = statusLabel,
                                        fontSize = 9.sp,
                                        fontWeight = FontWeight.Bold,
                                        color = statusColor,
                                        letterSpacing = 0.8.sp
                                    )
                                }
                            }
                        }
                        Text(
                            text = if (isPaused) "Call screening is temporarily paused" else "Silent native call screening enabled",
                            fontSize = 11.sp,
                            color = CgTextSecondary
                        )
                    }
                }

                Switch(
                    checked = !isPaused,
                    onCheckedChange = { onTogglePause() },
                    colors = cgSwitchColors()
                )
            }

            Spacer(modifier = Modifier.height(12.dp))

            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp)
            ) {
                HeroStatTile(
                    label = "BLOCKED",
                    value = totalBlocked.toString(),
                    accent = CgError,
                    modifier = Modifier.weight(1f),
                    onClick = onOpenSecurityOutlook
                )
                HeroStatTile(
                    label = "RULES",
                    value = totalRules.toString(),
                    accent = CgOrangeBright,
                    modifier = Modifier.weight(1f),
                    onClick = onOpenSecurityOutlook
                )
                HeroStatTile(
                    label = "OUTLOOK",
                    value = if (globalSpamEnabled) "FCC+" else "Local",
                    accent = CgSuccess,
                    modifier = Modifier.weight(1f),
                    onClick = onOpenSecurityOutlook
                )
            }

            if (isSyncing) {
                Spacer(modifier = Modifier.height(10.dp))
                LinearProgressIndicator(
                    modifier = Modifier
                        .fillMaxWidth()
                        .height(3.dp)
                        .clip(RoundedCornerShape(999.dp)),
                    color = CgOrange,
                    trackColor = CgSurfaceElevated
                )
            }
        }
    }
}

@Composable
private fun HeroStatTile(
    label: String,
    value: String,
    accent: Color,
    modifier: Modifier = Modifier,
    onClick: () -> Unit
) {
    Surface(
        onClick = onClick,
        color = CgBackground,
        shape = RoundedCornerShape(10.dp),
        border = BorderStroke(1.dp, CgBorder),
        modifier = modifier
    ) {
        Column(
            modifier = Modifier.padding(horizontal = 10.dp, vertical = 8.dp),
            horizontalAlignment = Alignment.Start
        ) {
            Text(
                text = label,
                fontSize = 9.sp,
                fontWeight = FontWeight.Bold,
                color = CgTextMuted,
                letterSpacing = 1.sp
            )
            Spacer(modifier = Modifier.height(2.dp))
            Text(
                text = value,
                fontSize = 15.sp,
                fontWeight = FontWeight.Bold,
                color = accent,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis
            )
        }
    }
}

@Composable
private fun CallGuardSetupCallout(
    perms: CallGuardPermissionState,
    onRequestCorePermissions: () -> Unit,
    onRequestRole: () -> Unit
) {
    Surface(
        color = CgOrangeContainer,
        shape = RoundedCornerShape(12.dp),
        border = BorderStroke(1.dp, CgOrange.copy(alpha = 0.5f)),
        modifier = Modifier.fillMaxWidth()
    ) {
        Row(
            modifier = Modifier.padding(horizontal = 12.dp, vertical = 10.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.SpaceBetween
        ) {
            Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.weight(1f)) {
                Icon(Icons.Default.Warning, contentDescription = null, tint = CgOrangeBright, modifier = Modifier.size(18.dp))
                Spacer(modifier = Modifier.width(8.dp))
                Text(
                    text = if (!perms.coreGranted) "Grant Phone & Contacts permissions" else "Enable Call Screening role",
                    fontSize = 12.sp,
                    fontWeight = FontWeight.Medium,
                    color = CgTextPrimary
                )
            }
            Spacer(modifier = Modifier.width(8.dp))
            Button(
                onClick = {
                    if (!perms.coreGranted) onRequestCorePermissions()
                    else onRequestRole()
                },
                colors = ButtonDefaults.buttonColors(containerColor = CgOrange, contentColor = CgBackground),
                contentPadding = PaddingValues(horizontal = 12.dp, vertical = 4.dp),
                shape = RoundedCornerShape(8.dp),
                modifier = Modifier.height(32.dp)
            ) {
                Text("Enable", fontSize = 11.sp, fontWeight = FontWeight.Bold)
            }
        }
    }
}

@Composable
private fun CallGuardHistoryTab(
    viewModel: CallGuardViewModel,
    logs: List<GroupedEnrichedCallLog>,
    searchQuery: String,
    selectedNumberIntel: PhoneLookupResult?
) {
    val context = LocalContext.current
    var selectedIndex by remember { mutableIntStateOf(-1) }
    var showSettings by remember { mutableStateOf(false) }
    var showDetailsEditor by remember { mutableStateOf(false) }
    var showClearDialog by remember { mutableStateOf(false) }

    val selectedEntry = if (selectedIndex in logs.indices) logs[selectedIndex] else null

    Column(modifier = Modifier.fillMaxSize()) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(8.dp)
        ) {
            CallGuardSearchBar(
                query = searchQuery,
                onQueryChange = { viewModel.updateSearchQuery(it) },
                modifier = Modifier.weight(1f)
            )
            if (logs.isNotEmpty() || searchQuery.isNotEmpty()) {
                Surface(
                    onClick = { showClearDialog = true },
                    color = CgSurface,
                    shape = RoundedCornerShape(12.dp),
                    border = BorderStroke(1.dp, CgBorder),
                    modifier = Modifier.size(52.dp)
                ) {
                    Box(contentAlignment = Alignment.Center) {
                        Icon(Icons.Default.DeleteSweep, contentDescription = "Clear All", tint = CgError, modifier = Modifier.size(20.dp))
                    }
                }
            }
        }

        Spacer(modifier = Modifier.height(10.dp))

        if (logs.isEmpty()) {
            Box(modifier = Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                Column(horizontalAlignment = Alignment.CenterHorizontally) {
                    Icon(Icons.Default.History, contentDescription = null, tint = CgTextMuted, modifier = Modifier.size(40.dp))
                    Spacer(modifier = Modifier.height(8.dp))
                    Text(
                        text = if (searchQuery.isNotEmpty()) "No matching callers found" else "No screened calls recorded yet",
                        fontSize = 14.sp,
                        fontWeight = FontWeight.Medium,
                        color = CgTextSecondary
                    )
                    Text(
                        text = "Incoming calls screened by Call Guard will appear here.",
                        fontSize = 12.sp,
                        color = CgTextMuted
                    )
                }
            }
        } else {
            LazyColumn(
                modifier = Modifier.fillMaxSize(),
                verticalArrangement = Arrangement.spacedBy(10.dp),
                contentPadding = PaddingValues(bottom = 24.dp)
            ) {
                itemsIndexed(logs, key = { _, item -> item.number }) { index, entry ->
                    CallGuardNumberCard(
                        headline = entry.headline,
                        subhead = if (entry.headline != entry.number) entry.number else null,
                        ownerName = entry.intel?.ownerName,
                        companyName = entry.intel?.companyName,
                        timestamp = entry.lastTimestamp,
                        isBlocked = entry.isBlocked,
                        callerInfo = entry.formattedInfo,
                        callCount = entry.count,
                        onClick = {
                            selectedIndex = index
                            showSettings = false
                            showDetailsEditor = false
                            viewModel.fetchIntelForNumber(entry.number)
                        }
                    )
                }
            }
        }
    }

    if (showClearDialog) {
        AlertDialog(
            onDismissRequest = { showClearDialog = false },
            containerColor = CgSurface,
            titleContentColor = CgTextPrimary,
            textContentColor = CgTextSecondary,
            title = { Text("Clear Call History") },
            text = { Text("Delete all recorded call logs? Your Blacklist and Whitelist rules will not be affected.") },
            confirmButton = {
                Button(
                    onClick = {
                        viewModel.clearHistory()
                        showClearDialog = false
                    },
                    colors = ButtonDefaults.buttonColors(containerColor = CgError, contentColor = Color.White)
                ) { Text("Clear All", fontWeight = FontWeight.Bold) }
            },
            dismissButton = {
                TextButton(onClick = { showClearDialog = false }) { Text("Cancel", color = CgTextSecondary) }
            }
        )
    }

    if (!showSettings && !showDetailsEditor && selectedEntry != null) {
        CallGuardNumberDetailsSheet(
            viewModel = viewModel,
            number = selectedEntry.number,
            label = selectedEntry.headline,
            intelResult = selectedNumberIntel,
            onDismiss = { selectedIndex = -1 },
            onOpenSettings = { showSettings = true },
            onNavigatePrevious = if (selectedIndex > 0) {
                {
                    selectedIndex--
                    viewModel.fetchIntelForNumber(logs[selectedIndex].number)
                }
            } else null,
            onNavigateNext = if (selectedIndex < logs.size - 1) {
                {
                    selectedIndex++
                    viewModel.fetchIntelForNumber(logs[selectedIndex].number)
                }
            } else null
        )
    }

    if (showSettings && selectedEntry != null) {
        CallGuardNumberActionMenu(
            viewModel = viewModel,
            number = selectedEntry.number,
            label = selectedEntry.headline,
            intelResult = selectedNumberIntel,
            onDismiss = { showSettings = false },
            onAddToWhitelist = { viewModel.addToWhitelist(selectedEntry.number, it) },
            onAddToBlacklist = { viewModel.addToBlacklist(selectedEntry.number, it) },
            onRemoveFromList = {
                viewModel.deleteNumberFromHistory(selectedEntry.number)
                selectedIndex = -1
            },
            removeLabel = "Remove from History",
            onEditLabel = {
                showSettings = false
                showDetailsEditor = true
            },
            onAddToContacts = { launchAddContactIntent(context, selectedEntry.number) },
            onCall = { launchCallIntent(context, selectedEntry.number) }
        )
    }

    if (showDetailsEditor && selectedEntry != null) {
        CallGuardEditDetailsDialog(
            number = selectedEntry.number,
            initialIntel = selectedNumberIntel,
            onDismiss = {
                showDetailsEditor = false
                selectedIndex = -1
            },
            onConfirm = { oldNum, updatedIntel ->
                viewModel.updateFullNumberDetails(oldNum, updatedIntel)
                showDetailsEditor = false
                selectedIndex = -1
            }
        )
    }
}

@Composable
private fun CallGuardListsTab(
    viewModel: CallGuardViewModel,
    blacklistFull: List<GroupedEnrichedCallLog>,
    whitelistFull: List<GroupedEnrichedCallLog>,
    searchQuery: String,
    selectedNumberIntel: PhoneLookupResult?
) {
    val context = LocalContext.current
    var listSubTab by remember { mutableIntStateOf(0) } // 0 = Blacklist, 1 = Whitelist
    var pendingFileUri by remember { mutableStateOf<Uri?>(null) }
    var showImportDialog by remember { mutableStateOf(false) }
    var showPasteDialog by remember { mutableStateOf(false) }
    var showAddSingleDialog by remember { mutableStateOf(false) }

    var selectedIndex by remember(listSubTab) { mutableIntStateOf(-1) }
    var showSettings by remember { mutableStateOf(false) }
    var showDetailsEditor by remember { mutableStateOf(false) }

    val filePicker = rememberLauncherForActivityResult(
        ActivityResultContracts.GetContent()
    ) { uri ->
        if (uri != null) {
            pendingFileUri = uri
            showImportDialog = true
        }
    }

    val activeList = if (listSubTab == 0) blacklistFull else whitelistFull
    val selectedEntry = if (selectedIndex in activeList.indices) activeList[selectedIndex] else null

    Column(modifier = Modifier.fillMaxSize()) {
        // Blacklist / Whitelist Sub-Tabs
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(8.dp)
        ) {
            listOf(
                Triple(0, "Blacklist (${blacklistFull.size})", Icons.Default.Block to CgError),
                Triple(1, "Whitelist (${whitelistFull.size})", Icons.Default.VerifiedUser to CgSuccess)
            ).forEach { (idx, title, iconAndTint) ->
                val selected = listSubTab == idx
                val (icon, tint) = iconAndTint
                Surface(
                    onClick = { listSubTab = idx },
                    color = if (selected) CgSurfaceElevated else CgSurface,
                    shape = RoundedCornerShape(10.dp),
                    border = BorderStroke(1.dp, if (selected) tint.copy(alpha = 0.6f) else CgBorder),
                    modifier = Modifier.weight(1f)
                ) {
                    Row(
                        modifier = Modifier.padding(vertical = 9.dp, horizontal = 10.dp),
                        horizontalArrangement = Arrangement.Center,
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        Icon(icon, contentDescription = null, tint = if (selected) tint else CgTextSecondary, modifier = Modifier.size(16.dp))
                        Spacer(modifier = Modifier.width(6.dp))
                        Text(
                            text = title,
                            fontSize = 12.sp,
                            fontWeight = if (selected) FontWeight.Bold else FontWeight.Medium,
                            color = if (selected) CgTextPrimary else CgTextSecondary
                        )
                    }
                }
            }
        }

        Spacer(modifier = Modifier.height(10.dp))

        CallGuardSearchBar(
            query = searchQuery,
            onQueryChange = { viewModel.updateSearchQuery(it) }
        )

        Spacer(modifier = Modifier.height(8.dp))

        // Action Bar
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(8.dp)
        ) {
            OutlinedButton(
                onClick = { showAddSingleDialog = true },
                border = BorderStroke(1.dp, CgOrange.copy(alpha = 0.55f)),
                colors = ButtonDefaults.outlinedButtonColors(
                    containerColor = CgOrangeContainer,
                    contentColor = CgOrangeBright
                ),
                shape = RoundedCornerShape(10.dp),
                contentPadding = PaddingValues(horizontal = 10.dp, vertical = 6.dp),
                modifier = Modifier.weight(1f)
            ) {
                Icon(Icons.Default.Add, contentDescription = null, modifier = Modifier.size(16.dp))
                Spacer(modifier = Modifier.width(4.dp))
                Text("Add One", fontSize = 12.sp, fontWeight = FontWeight.SemiBold)
            }
            OutlinedButton(
                onClick = { showPasteDialog = true },
                border = BorderStroke(1.dp, CgBorder),
                colors = ButtonDefaults.outlinedButtonColors(
                    containerColor = CgSurface,
                    contentColor = CgTextPrimary
                ),
                shape = RoundedCornerShape(10.dp),
                contentPadding = PaddingValues(horizontal = 10.dp, vertical = 6.dp),
                modifier = Modifier.weight(1f)
            ) {
                Icon(Icons.Default.ContentPaste, contentDescription = null, modifier = Modifier.size(15.dp))
                Spacer(modifier = Modifier.width(4.dp))
                Text("Paste", fontSize = 12.sp, fontWeight = FontWeight.SemiBold)
            }
            OutlinedButton(
                onClick = { filePicker.launch("*/*") },
                border = BorderStroke(1.dp, CgBorder),
                colors = ButtonDefaults.outlinedButtonColors(
                    containerColor = CgSurface,
                    contentColor = CgTextPrimary
                ),
                shape = RoundedCornerShape(10.dp),
                contentPadding = PaddingValues(horizontal = 10.dp, vertical = 6.dp),
                modifier = Modifier.weight(1f)
            ) {
                Icon(Icons.Default.FileUpload, contentDescription = null, modifier = Modifier.size(15.dp))
                Spacer(modifier = Modifier.width(4.dp))
                Text("Import", fontSize = 12.sp, fontWeight = FontWeight.SemiBold)
            }
        }

        Spacer(modifier = Modifier.height(10.dp))

        if (activeList.isEmpty()) {
            Box(modifier = Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                Text(
                    text = if (searchQuery.isNotEmpty()) "No matching entries found."
                    else if (listSubTab == 0) "Blacklist is empty." else "Whitelist is empty.",
                    color = CgTextMuted,
                    fontSize = 13.sp
                )
            }
        } else {
            LazyColumn(
                modifier = Modifier.fillMaxSize(),
                verticalArrangement = Arrangement.spacedBy(10.dp),
                contentPadding = PaddingValues(bottom = 24.dp)
            ) {
                itemsIndexed(activeList, key = { _, item -> item.number }) { index, entry ->
                    CallGuardNumberCard(
                        headline = entry.headline,
                        subhead = if (entry.headline != entry.number) entry.number else null,
                        ownerName = entry.intel?.ownerName,
                        companyName = entry.intel?.companyName,
                        timestamp = entry.lastTimestamp,
                        isBlocked = listSubTab == 0,
                        callerInfo = entry.formattedInfo,
                        callCount = entry.count,
                        onClick = {
                            selectedIndex = index
                            showSettings = false
                            showDetailsEditor = false
                            viewModel.fetchIntelForNumber(entry.number)
                        }
                    )
                }
            }
        }
    }

    if (showAddSingleDialog) {
        CgAddSingleNumberDialog(
            isBlacklist = listSubTab == 0,
            onDismiss = { showAddSingleDialog = false },
            onConfirm = { num, label ->
                if (listSubTab == 0) viewModel.addToBlacklist(num, label)
                else viewModel.addToWhitelist(num, label)
                showAddSingleDialog = false
            }
        )
    }

    if (showImportDialog && pendingFileUri != null) {
        AlertDialog(
            onDismissRequest = { showImportDialog = false },
            containerColor = CgSurface,
            titleContentColor = CgTextPrimary,
            textContentColor = CgTextSecondary,
            title = { Text("Import Call Guard Data") },
            text = { Text("Auto-detect and restore a full Call Guard Shield .bak backup, or import a plain-text list of numbers.") },
            confirmButton = {
                Button(
                    onClick = {
                        viewModel.importNumbers(pendingFileUri!!)
                        showImportDialog = false
                    },
                    colors = ButtonDefaults.buttonColors(containerColor = CgOrange, contentColor = CgBackground)
                ) { Text("Import", fontWeight = FontWeight.Bold) }
            },
            dismissButton = {
                TextButton(onClick = { showImportDialog = false }) { Text("Cancel", color = CgTextSecondary) }
            }
        )
    }

    if (showPasteDialog) {
        CgPasteNumbersDialog(
            defaultBlacklist = listSubTab == 0,
            onDismiss = { showPasteDialog = false },
            onConfirm = { text, toBlacklist ->
                viewModel.pasteNumbers(text, toBlacklist)
                showPasteDialog = false
            }
        )
    }

    if (!showSettings && !showDetailsEditor && selectedEntry != null) {
        CallGuardNumberDetailsSheet(
            viewModel = viewModel,
            number = selectedEntry.number,
            label = selectedEntry.headline,
            intelResult = selectedNumberIntel,
            onDismiss = { selectedIndex = -1 },
            onOpenSettings = { showSettings = true },
            onNavigatePrevious = if (selectedIndex > 0) {
                {
                    selectedIndex--
                    viewModel.fetchIntelForNumber(activeList[selectedIndex].number)
                }
            } else null,
            onNavigateNext = if (selectedIndex < activeList.size - 1) {
                {
                    selectedIndex++
                    viewModel.fetchIntelForNumber(activeList[selectedIndex].number)
                }
            } else null
        )
    }

    if (showSettings && selectedEntry != null) {
        CallGuardNumberActionMenu(
            viewModel = viewModel,
            number = selectedEntry.number,
            label = selectedEntry.headline,
            intelResult = selectedNumberIntel,
            onDismiss = { showSettings = false },
            onAddToWhitelist = { l -> viewModel.addToWhitelist(selectedEntry.number, l) },
            onAddToBlacklist = { l -> viewModel.addToBlacklist(selectedEntry.number, l) },
            onRemoveFromList = {
                if (activeList.size > 1) {
                    val nextIdx = if (selectedIndex < activeList.size - 1) selectedIndex else selectedIndex - 1
                    val nextEntry = if (selectedIndex < activeList.size - 1) activeList[selectedIndex + 1] else activeList[selectedIndex - 1]
                    viewModel.fetchIntelForNumber(nextEntry.number)
                    selectedIndex = nextIdx
                } else {
                    selectedIndex = -1
                }
                if (listSubTab == 0) {
                    viewModel.removeFromBlacklist(BlacklistEntry(selectedEntry.number, selectedEntry.label))
                } else {
                    viewModel.removeFromWhitelist(WhitelistEntry(selectedEntry.number, selectedEntry.label))
                }
            },
            onEditLabel = {
                showSettings = false
                showDetailsEditor = true
            },
            onAddToContacts = { launchAddContactIntent(context, selectedEntry.number) },
            onCall = { launchCallIntent(context, selectedEntry.number) }
        )
    }

    if (showDetailsEditor && selectedEntry != null) {
        CallGuardEditDetailsDialog(
            number = selectedEntry.number,
            initialIntel = selectedNumberIntel,
            onDismiss = {
                showDetailsEditor = false
                selectedIndex = -1
            },
            onConfirm = { oldNum, updatedIntel ->
                viewModel.updateFullNumberDetails(oldNum, updatedIntel)
                showDetailsEditor = false
                selectedIndex = -1
            }
        )
    }
}

@Composable
private fun CallGuardControlsTab(
    viewModel: CallGuardViewModel,
    perms: CallGuardPermissionState,
    isSyncing: Boolean,
    isBackupActive: Boolean,
    globalSpamCount: Int,
    onRequestCorePermissions: () -> Unit,
    onRequestRole: () -> Unit,
    onRequestStorage: () -> Unit,
    onOpenSecurityOutlook: () -> Unit
) {
    val context = LocalContext.current
    val clipboard = LocalClipboardManager.current
    val settings by viewModel.settings.collectAsState()
    val consoleLogs by viewModel.consoleLogs.collectAsState()

    var exportData by remember { mutableStateOf("") }

    val fileSaver = rememberLauncherForActivityResult(
        ActivityResultContracts.CreateDocument("application/octet-stream")
    ) { uri ->
        uri?.let {
            try {
                context.contentResolver.openFileDescriptor(it, "wt")?.use { descriptor ->
                    FileOutputStream(descriptor.fileDescriptor).use { stream ->
                        stream.write(exportData.toByteArray())
                    }
                }
                Toast.makeText(context, "Call Guard backup saved!", Toast.LENGTH_SHORT).show()
            } catch (e: Exception) {
                Toast.makeText(context, "Error saving backup: ${e.message}", Toast.LENGTH_LONG).show()
            }
        }
    }

    val filePicker = rememberLauncherForActivityResult(
        ActivityResultContracts.GetContent()
    ) { uri ->
        uri?.let { viewModel.importNumbers(it) }
    }

    val openAppSettings = {
        runCatching {
            val intent = Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS).apply {
                data = Uri.parse("package:${context.packageName}")
            }
            context.startActivity(intent)
        }
    }

    LazyColumn(
        modifier = Modifier.fillMaxSize(),
        verticalArrangement = Arrangement.spacedBy(12.dp),
        contentPadding = PaddingValues(bottom = 28.dp)
    ) {
        // Security Outlook Shortcut
        item {
            Card(
                onClick = onOpenSecurityOutlook,
                shape = RoundedCornerShape(14.dp),
                colors = CardDefaults.cardColors(containerColor = CgSurface),
                border = BorderStroke(1.dp, CgBorder)
            ) {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(14.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.SpaceBetween
                ) {
                    Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.weight(1f)) {
                        Icon(Icons.Default.Shield, contentDescription = null, tint = CgOrange, modifier = Modifier.size(20.dp))
                        Spacer(modifier = Modifier.width(12.dp))
                        Column {
                            Text("Protection Outlook", fontSize = 14.sp, fontWeight = FontWeight.SemiBold, color = CgTextPrimary)
                            Text("View shield posture, recommendations, and threat alerts.", fontSize = 12.sp, color = CgTextSecondary)
                        }
                    }
                    Icon(Icons.Default.ChevronRight, contentDescription = null, tint = CgTextMuted)
                }
            }
        }

        // Permissions & Role Checklist
        item {
            SectionHeader("PERMISSIONS & CALL SCREENING ROLE")
            Card(
                shape = RoundedCornerShape(14.dp),
                colors = CardDefaults.cardColors(containerColor = CgSurface),
                border = BorderStroke(1.dp, CgBorder)
            ) {
                Column(modifier = Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    CgPermissionRow(
                        title = "Call Screening Role (Silent Block)",
                        granted = perms.callScreeningRoleGranted || !perms.callScreeningRoleAvailable,
                        onClick = { if (!perms.callScreeningRoleGranted) onRequestRole() else openAppSettings() }
                    )
                    HorizontalDivider(color = CgBorder)
                    CgPermissionRow(
                        title = "Contacts Access",
                        granted = perms.contactsGranted,
                        onClick = { if (!perms.contactsGranted) onRequestCorePermissions() else openAppSettings() }
                    )
                    HorizontalDivider(color = CgBorder)
                    CgPermissionRow(
                        title = "Phone & Call Log Access",
                        granted = perms.phoneStateGranted,
                        onClick = { if (!perms.phoneStateGranted) onRequestCorePermissions() else openAppSettings() }
                    )
                    HorizontalDivider(color = CgBorder)
                    CgPermissionRow(
                        title = "Local Backup Storage Access",
                        granted = perms.storageGranted,
                        onClick = { if (!perms.storageGranted) onRequestStorage() else openAppSettings() }
                    )
                }
            }
        }

        // Security Zones
        item {
            SectionHeader("SECURITY ZONES")
            Card(
                shape = RoundedCornerShape(14.dp),
                colors = CardDefaults.cardColors(containerColor = CgSurface),
                border = BorderStroke(1.dp, CgBorder)
            ) {
                Column(modifier = Modifier.padding(14.dp)) {
                    CgSettingToggle(
                        title = "Enable Whitelist",
                        description = "Always allow numbers on your custom whitelist.",
                        checked = settings.whitelistEnabled,
                        onCheckedChange = { viewModel.updateWhitelistEnabled(it) }
                    )
                    HorizontalDivider(color = CgBorder, modifier = Modifier.padding(vertical = 8.dp))
                    CgSettingToggle(
                        title = "Allow Only from Contacts",
                        description = "Strict mode: only people in your address book can ring.",
                        checked = settings.allowOnlyContacts,
                        onCheckedChange = { viewModel.updateSetting(allowOnlyContacts = it) }
                    )
                    HorizontalDivider(color = CgBorder, modifier = Modifier.padding(vertical = 8.dp))
                    CgSettingToggle(
                        title = "Enable Blacklist",
                        description = "Enforce blocking rules from your manual blacklist.",
                        checked = settings.blacklistEnabled,
                        onCheckedChange = { viewModel.updateBlacklistEnabled(it) }
                    )
                    HorizontalDivider(color = CgBorder, modifier = Modifier.padding(vertical = 8.dp))
                    CgSettingToggle(
                        title = "Block Unknown ID",
                        description = "Reject calls with hidden or restricted caller ID.",
                        checked = settings.blockUnknown,
                        onCheckedChange = { viewModel.updateSetting(blockUnknown = it) }
                    )
                    HorizontalDivider(color = CgBorder, modifier = Modifier.padding(vertical = 8.dp))
                    CgSettingToggle(
                        title = "Block International Calls",
                        description = "Reject incoming non-US (+1) international calls.",
                        checked = settings.blockInternational,
                        onCheckedChange = { viewModel.updateSetting(blockInternational = it) }
                    )
                }
            }
        }

        // Global Spam Database
        item {
            SectionHeader("GLOBAL SPAM DATABASE")
            Card(
                shape = RoundedCornerShape(14.dp),
                colors = CardDefaults.cardColors(containerColor = CgSurface),
                border = BorderStroke(1.dp, CgBorder)
            ) {
                Column(modifier = Modifier.padding(14.dp)) {
                    val isGlobalEnabled = settings.enabledDictionaries.contains("global")
                    CgSettingToggle(
                        title = "FCC & Community Spam Database",
                        description = "Automatically block 2,000+ reported robocall numbers and hot ranges ($globalSpamCount cached).",
                        checked = isGlobalEnabled,
                        onCheckedChange = { viewModel.updateDictionaryEnabled("global", it) }
                    )
                    if (isGlobalEnabled) {
                        HorizontalDivider(color = CgBorder, modifier = Modifier.padding(vertical = 10.dp))
                        val dateFormat = SimpleDateFormat("MMM dd, HH:mm", Locale.getDefault())
                        val lastSyncText = if (settings.lastSyncTime == 0L) "Never synced" else "Last sync: ${dateFormat.format(Date(settings.lastSyncTime))}"
                        val nextSyncText = if (settings.lastSyncTime == 0L) "Next sync: Pending"
                        else "Next sync: ${dateFormat.format(Date(settings.lastSyncTime + 30L * 24 * 60 * 60 * 1000))}"

                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically
                        ) {
                            Column(modifier = Modifier.weight(1f)) {
                                Text(lastSyncText, fontSize = 12.sp, color = CgTextSecondary)
                                Text(nextSyncText, fontSize = 11.sp, color = CgTextMuted)
                            }
                            Button(
                                onClick = { viewModel.forceSync() },
                                enabled = !isSyncing,
                                colors = ButtonDefaults.buttonColors(containerColor = CgOrange, contentColor = CgBackground),
                                shape = RoundedCornerShape(9.dp)
                            ) {
                                Icon(Icons.Default.Refresh, contentDescription = null, modifier = Modifier.size(16.dp))
                                Spacer(modifier = Modifier.width(6.dp))
                                Text(if (isSyncing) "Syncing..." else "Sync Now", fontSize = 12.sp, fontWeight = FontWeight.Bold)
                            }
                        }
                    }
                }
            }
        }

        // Local Backup & Export/Restore
        item {
            SectionHeader("LOCAL BACKUP & .BAK EXPORT")
            Card(
                shape = RoundedCornerShape(14.dp),
                colors = CardDefaults.cardColors(containerColor = CgSurface),
                border = BorderStroke(1.dp, CgBorder)
            ) {
                Column(modifier = Modifier.padding(14.dp)) {
                    CgSettingToggle(
                        title = "Automatic Daily Local Backup",
                        description = "Overwrites ${LocalBackupManager.getDisplayBackupPath()}/${LocalBackupManager.BACKUP_FILE_NAME} daily with lists, call logs, and rules.",
                        checked = settings.autoLocalBackupEnabled,
                        onCheckedChange = { enabled ->
                            viewModel.updateAutoLocalBackupEnabled(enabled)
                            if (enabled && !perms.storageGranted) onRequestStorage()
                        }
                    )
                    HorizontalDivider(color = CgBorder, modifier = Modifier.padding(vertical = 10.dp))

                    val dateFormat = SimpleDateFormat("MMM dd, HH:mm", Locale.getDefault())
                    val lastBackupText = if (settings.lastLocalBackupTime == 0L) "Never backed up"
                    else "Last backup: ${dateFormat.format(Date(settings.lastLocalBackupTime))}"

                    Text(lastBackupText, fontSize = 12.sp, color = CgTextSecondary)
                    Text(
                        text = if (perms.storageGranted) "Storage Access: Granted" else "Storage Access: Permission Required",
                        fontSize = 11.sp,
                        fontWeight = FontWeight.SemiBold,
                        color = if (perms.storageGranted) CgSuccess else CgOrangeBright,
                        modifier = Modifier.padding(top = 2.dp)
                    )

                    Spacer(modifier = Modifier.height(10.dp))

                    if (settings.autoLocalBackupEnabled && !perms.storageGranted) {
                        Button(
                            onClick = onRequestStorage,
                            modifier = Modifier.fillMaxWidth(),
                            colors = ButtonDefaults.buttonColors(containerColor = CgOrange, contentColor = CgBackground),
                            shape = RoundedCornerShape(10.dp)
                        ) {
                            Icon(Icons.Default.FolderOpen, contentDescription = null, modifier = Modifier.size(16.dp))
                            Spacer(modifier = Modifier.width(8.dp))
                            Text("Grant Storage Access", fontWeight = FontWeight.Bold)
                        }
                    } else {
                        Button(
                            onClick = {
                                if (!perms.storageGranted) onRequestStorage()
                                else viewModel.triggerLocalBackupNow()
                            },
                            enabled = !isBackupActive,
                            modifier = Modifier.fillMaxWidth(),
                            colors = ButtonDefaults.buttonColors(containerColor = CgOrange, contentColor = CgBackground),
                            shape = RoundedCornerShape(10.dp)
                        ) {
                            Icon(Icons.Default.Save, contentDescription = null, modifier = Modifier.size(16.dp))
                            Spacer(modifier = Modifier.width(8.dp))
                            Text(if (isBackupActive) "Backing Up..." else "Backup Now", fontWeight = FontWeight.Bold)
                        }
                    }

                    Spacer(modifier = Modifier.height(10.dp))

                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.spacedBy(8.dp)
                    ) {
                        OutlinedButton(
                            onClick = {
                                viewModel.getFullBackupData { data ->
                                    exportData = data
                                    fileSaver.launch("Call_Guard_Shield.bak")
                                }
                            },
                            border = BorderStroke(1.dp, CgBorder),
                            colors = ButtonDefaults.outlinedButtonColors(containerColor = CgSurfaceElevated, contentColor = CgTextPrimary),
                            shape = RoundedCornerShape(10.dp),
                            modifier = Modifier.weight(1f)
                        ) { Text("Export .bak", fontSize = 12.sp, fontWeight = FontWeight.SemiBold) }

                        OutlinedButton(
                            onClick = { filePicker.launch("*/*") },
                            border = BorderStroke(1.dp, CgBorder),
                            colors = ButtonDefaults.outlinedButtonColors(containerColor = CgSurfaceElevated, contentColor = CgTextPrimary),
                            shape = RoundedCornerShape(10.dp),
                            modifier = Modifier.weight(1f)
                        ) { Text("Restore .bak", fontSize = 12.sp, fontWeight = FontWeight.SemiBold) }
                    }
                }
            }
        }

        // Technical Console
        item {
            SectionHeader("TECHNICAL CONSOLE")
            Card(
                shape = RoundedCornerShape(14.dp),
                colors = CardDefaults.cardColors(containerColor = Color(0xFF0D0D0F)),
                border = BorderStroke(1.dp, CgBorder)
            ) {
                Column(modifier = Modifier.padding(12.dp)) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        Text("Screening Activity", fontSize = 11.sp, color = CgTextMuted, fontWeight = FontWeight.SemiBold)
                        Row(verticalAlignment = Alignment.CenterVertically) {
                            Text("Debug", fontSize = 11.sp, color = CgTextSecondary)
                            Switch(
                                checked = settings.debugEnabled,
                                onCheckedChange = { viewModel.updateDebugEnabled(it) },
                                colors = cgSwitchColors(),
                                modifier = Modifier.scale(0.65f)
                            )
                            TextButton(onClick = {
                                val text = consoleLogs.joinToString("\n") { "[${it.formattedTime}] ${it.tag}: ${it.message}" }
                                if (text.isNotBlank()) {
                                    clipboard.setText(AnnotatedString(text))
                                    Toast.makeText(context, "Logs copied", Toast.LENGTH_SHORT).show()
                                }
                            }) { Text("Copy", fontSize = 11.sp, color = CgOrangeBright) }
                            TextButton(onClick = { viewModel.clearConsole() }) {
                                Text("Clear", fontSize = 11.sp, color = CgError)
                            }
                        }
                    }
                    Box(modifier = Modifier.height(150.dp).fillMaxWidth()) {
                        if (consoleLogs.isEmpty()) {
                            Text(
                                "No call screening activity recorded yet.",
                                modifier = Modifier.align(Alignment.Center),
                                fontSize = 12.sp,
                                color = CgTextMuted
                            )
                        } else {
                            LazyColumn(modifier = Modifier.fillMaxSize()) {
                                items(consoleLogs) { entry ->
                                    Text(
                                        text = "[${entry.formattedTime}] ${entry.tag}: ${entry.message}",
                                        fontSize = 11.sp,
                                        fontFamily = FontFamily.Monospace,
                                        color = when (entry.level) {
                                            CallGuardLogLevel.ERROR -> CgError
                                            CallGuardLogLevel.WARN -> CgOrangeBright
                                            CallGuardLogLevel.INFO -> CgTextSecondary
                                        },
                                        modifier = Modifier.padding(vertical = 1.dp)
                                    )
                                }
                            }
                        }
                    }
                }
            }
        }

        // Cache Management
        item {
            Card(
                shape = RoundedCornerShape(14.dp),
                colors = CardDefaults.cardColors(containerColor = CgSurface),
                border = BorderStroke(1.dp, CgBorder)
            ) {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(14.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.SpaceBetween
                ) {
                    Column(modifier = Modifier.weight(1f)) {
                        Text("Caller Lookup Cache", fontSize = 14.sp, fontWeight = FontWeight.SemiBold, color = CgTextPrimary)
                        Text("Clear saved caller details cache.", fontSize = 12.sp, color = CgTextSecondary)
                    }
                    OutlinedButton(
                        onClick = { viewModel.clearLookupCache() },
                        border = BorderStroke(1.dp, CgError.copy(alpha = 0.5f)),
                        colors = ButtonDefaults.outlinedButtonColors(containerColor = CgErrorContainer, contentColor = CgError),
                        shape = RoundedCornerShape(9.dp)
                    ) { Text("Clear", fontSize = 12.sp, fontWeight = FontWeight.Bold) }
                }
            }
        }
    }
}

@Composable
private fun SectionHeader(title: String) {
    Text(
        text = title,
        fontSize = 10.sp,
        fontWeight = FontWeight.Bold,
        color = CgOrange,
        letterSpacing = 1.6.sp,
        modifier = Modifier.padding(bottom = 6.dp, start = 2.dp)
    )
}

@Composable
private fun CgPermissionRow(title: String, granted: Boolean, onClick: () -> Unit) {
    Row(
        modifier = Modifier
            .fillMaxWidth()
            .clickable { onClick() }
            .padding(vertical = 4.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.SpaceBetween
    ) {
        Text(title, fontSize = 13.sp, color = CgTextPrimary, modifier = Modifier.weight(1f))
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(
                text = if (granted) "GRANTED" else "TAP TO GRANT",
                fontSize = 10.sp,
                fontWeight = FontWeight.Bold,
                color = if (granted) CgSuccess else CgOrangeBright,
                letterSpacing = 0.6.sp
            )
            Spacer(modifier = Modifier.width(6.dp))
            Icon(
                imageVector = if (granted) Icons.Default.CheckCircle else Icons.Default.Warning,
                contentDescription = null,
                tint = if (granted) CgSuccess else CgOrangeBright,
                modifier = Modifier.size(16.dp)
            )
        }
    }
}

@Composable
private fun CgSettingToggle(
    title: String,
    description: String,
    checked: Boolean,
    onCheckedChange: (Boolean) -> Unit
) {
    Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically
    ) {
        Column(modifier = Modifier.weight(1f).padding(end = 12.dp)) {
            Text(title, fontSize = 14.sp, fontWeight = FontWeight.Medium, color = CgTextPrimary)
            Text(description, fontSize = 12.sp, color = CgTextSecondary)
        }
        Switch(checked = checked, onCheckedChange = onCheckedChange, colors = cgSwitchColors())
    }
}

@Composable
private fun CgAddSingleNumberDialog(
    isBlacklist: Boolean,
    onDismiss: () -> Unit,
    onConfirm: (String, String?) -> Unit
) {
    var number by remember { mutableStateOf("") }
    var label by remember { mutableStateOf("") }

    AlertDialog(
        onDismissRequest = onDismiss,
        containerColor = CgSurface,
        titleContentColor = CgTextPrimary,
        textContentColor = CgTextSecondary,
        title = { Text(if (isBlacklist) "Block Number" else "Allow Number") },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                OutlinedTextField(
                    value = number,
                    onValueChange = { number = it },
                    label = { Text("Phone Number or Prefix") },
                    colors = cgTextFieldColors(),
                    modifier = Modifier.fillMaxWidth()
                )
                OutlinedTextField(
                    value = label,
                    onValueChange = { label = it },
                    label = { Text("Label (Optional)") },
                    colors = cgTextFieldColors(),
                    modifier = Modifier.fillMaxWidth()
                )
            }
        },
        confirmButton = {
            Button(
                onClick = { if (number.isNotBlank()) onConfirm(number, label.ifEmpty { null }) },
                colors = ButtonDefaults.buttonColors(containerColor = CgOrange, contentColor = CgBackground)
            ) { Text("Add", fontWeight = FontWeight.Bold) }
        },
        dismissButton = {
            TextButton(onClick = onDismiss) { Text("Cancel", color = CgTextSecondary) }
        }
    )
}

@Composable
private fun CgPasteNumbersDialog(
    defaultBlacklist: Boolean,
    onDismiss: () -> Unit,
    onConfirm: (String, Boolean) -> Unit
) {
    var text by remember { mutableStateOf("") }
    var toBlacklist by remember { mutableStateOf(defaultBlacklist) }

    AlertDialog(
        onDismissRequest = onDismiss,
        containerColor = CgSurface,
        titleContentColor = CgTextPrimary,
        textContentColor = CgTextSecondary,
        title = { Text("Paste Numbers") },
        text = {
            Column(modifier = Modifier.fillMaxWidth()) {
                Text("Format: Label: Number (one per line)", fontSize = 12.sp, color = CgTextSecondary)
                OutlinedTextField(
                    value = text,
                    onValueChange = { text = it },
                    modifier = Modifier
                        .fillMaxWidth()
                        .height(180.dp)
                        .padding(top = 8.dp),
                    placeholder = { Text("Spam: +18005551234") },
                    colors = cgTextFieldColors()
                )
                Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.padding(top = 8.dp)) {
                    RadioButton(
                        selected = toBlacklist,
                        onClick = { toBlacklist = true },
                        colors = RadioButtonDefaults.colors(selectedColor = CgOrange, unselectedColor = CgTextSecondary)
                    )
                    Text("Blacklist", color = CgTextPrimary, modifier = Modifier.clickable { toBlacklist = true })
                    Spacer(modifier = Modifier.width(16.dp))
                    RadioButton(
                        selected = !toBlacklist,
                        onClick = { toBlacklist = false },
                        colors = RadioButtonDefaults.colors(selectedColor = CgOrange, unselectedColor = CgTextSecondary)
                    )
                    Text("Whitelist", color = CgTextPrimary, modifier = Modifier.clickable { toBlacklist = false })
                }
            }
        },
        confirmButton = {
            Button(
                onClick = { onConfirm(text, toBlacklist) },
                colors = ButtonDefaults.buttonColors(containerColor = CgOrange, contentColor = CgBackground)
            ) { Text("Import", fontWeight = FontWeight.Bold) }
        },
        dismissButton = {
            TextButton(onClick = onDismiss) { Text("Cancel", color = CgTextSecondary) }
        }
    )
}

private fun launchAddContactIntent(context: Context, number: String) {
    runCatching {
        val intent = Intent(Intent.ACTION_INSERT).apply {
            type = ContactsContract.Contacts.CONTENT_TYPE
            putExtra(ContactsContract.Intents.Insert.PHONE, number)
        }
        context.startActivity(intent)
    }
}

private fun launchCallIntent(context: Context, number: String) {
    runCatching {
        val intent = Intent(Intent.ACTION_DIAL).apply {
            data = Uri.parse("tel:$number")
        }
        context.startActivity(intent)
    }
}
