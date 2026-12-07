package com.xconflictionx.xprivacyguard.callguard.ui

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
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.automirrored.filled.ArrowForward
import androidx.compose.material.icons.automirrored.filled.CompareArrows
import androidx.compose.material.icons.filled.Block
import androidx.compose.material.icons.filled.Cancel
import androidx.compose.material.icons.filled.Check
import androidx.compose.material.icons.filled.CheckCircle
import androidx.compose.material.icons.filled.Clear
import androidx.compose.material.icons.filled.ContentCopy
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.Edit
import androidx.compose.material.icons.filled.History
import androidx.compose.material.icons.filled.Info
import androidx.compose.material.icons.filled.MoreVert
import androidx.compose.material.icons.filled.PersonAdd
import androidx.compose.material.icons.filled.Phone
import androidx.compose.material.icons.filled.Search
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material.icons.filled.Shield
import androidx.compose.material.icons.filled.VerifiedUser
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.BottomSheetDefaults
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.ListItem
import androidx.compose.material3.ListItemDefaults
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalClipboardManager
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.text.AnnotatedString
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import com.xconflictionx.xprivacyguard.callguard.data.entity.GroupedEnrichedCallLog
import com.xconflictionx.xprivacyguard.callguard.data.entity.PhoneLookupResult
import com.xconflictionx.xprivacyguard.callguard.logic.PhoneHelper
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

// Antigravity Dark Gray + Cloudflare Orange palette (matching XPrivacyGuardApp)
internal val CgOrange = Color(0xFFF38020)
internal val CgOrangeBright = Color(0xFFFAAD3F)
internal val CgOrangeContainer = Color(0xFF2B1B0E)
internal val CgBackground = Color(0xFF121214)
internal val CgSurface = Color(0xFF1A1A1E)
internal val CgSurfaceElevated = Color(0xFF222227)
internal val CgBorder = Color(0xFF2C2C33)
internal val CgTextPrimary = Color(0xFFF4F4F5)
internal val CgTextSecondary = Color(0xFFA1A1AA)
internal val CgTextMuted = Color(0xFF71717A)
internal val CgSuccess = Color(0xFF22C55E)
internal val CgSuccessContainer = Color(0xFF0E2918)
internal val CgError = Color(0xFFEF4444)
internal val CgErrorContainer = Color(0xFF331417)

@Composable
internal fun cgTextFieldColors() = OutlinedTextFieldDefaults.colors(
    focusedBorderColor = CgOrange,
    unfocusedBorderColor = CgBorder,
    focusedContainerColor = CgBackground,
    unfocusedContainerColor = CgBackground,
    focusedTextColor = CgTextPrimary,
    unfocusedTextColor = CgTextPrimary,
    cursorColor = CgOrange,
    focusedLabelColor = CgOrange,
    unfocusedLabelColor = CgTextSecondary,
    focusedPlaceholderColor = CgTextMuted,
    unfocusedPlaceholderColor = CgTextMuted
)

@Composable
internal fun cgSwitchColors() = SwitchDefaults.colors(
    checkedThumbColor = Color(0xFF121214),
    checkedTrackColor = CgOrange,
    uncheckedThumbColor = CgTextSecondary,
    uncheckedTrackColor = CgSurfaceElevated,
    uncheckedBorderColor = CgBorder
)

@Composable
fun CallGuardSearchBar(
    query: String,
    onQueryChange: (String) -> Unit,
    modifier: Modifier = Modifier,
    placeholder: String = "Search numbers, labels, or businesses..."
) {
    OutlinedTextField(
        value = query,
        onValueChange = onQueryChange,
        modifier = modifier.fillMaxWidth(),
        placeholder = { Text(placeholder, fontSize = 13.sp, color = CgTextMuted) },
        leadingIcon = {
            Icon(
                Icons.Default.Search,
                contentDescription = null,
                modifier = Modifier.size(18.dp),
                tint = CgOrange
            )
        },
        trailingIcon = {
            if (query.isNotEmpty()) {
                IconButton(onClick = { onQueryChange("") }) {
                    Icon(
                        Icons.Default.Clear,
                        contentDescription = "Clear",
                        modifier = Modifier.size(18.dp),
                        tint = CgTextSecondary
                    )
                }
            }
        },
        singleLine = true,
        shape = RoundedCornerShape(12.dp),
        colors = cgTextFieldColors()
    )
}

@Composable
fun CallGuardNumberCard(
    headline: String,
    subhead: String?,
    ownerName: String? = null,
    companyName: String? = null,
    callerId: String? = null,
    timestamp: Long? = null,
    isBlocked: Boolean,
    isContact: Boolean = false,
    callerInfo: String? = null,
    reason: String? = null,
    callCount: Int = 0,
    onClick: () -> Unit
) {
    val locale = LocalConfiguration.current.locales[0]
    val date = timestamp?.takeIf { it > 0 }?.let {
        SimpleDateFormat("MMM dd, HH:mm", locale).format(Date(it))
    }

    val cardBorder = if (isBlocked) CgError.copy(alpha = 0.35f) else CgBorder
    val badgeBg = if (isBlocked) CgErrorContainer else CgSuccessContainer
    val badgeFg = if (isBlocked) CgError else CgSuccess

    Card(
        modifier = Modifier
            .fillMaxWidth()
            .clickable { onClick() },
        shape = RoundedCornerShape(14.dp),
        colors = CardDefaults.cardColors(containerColor = CgSurface),
        border = BorderStroke(1.dp, cardBorder)
    ) {
        Column(modifier = Modifier.padding(14.dp)) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.Top
            ) {
                Row(
                    modifier = Modifier.weight(1f),
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    Box(
                        contentAlignment = Alignment.Center,
                        modifier = Modifier
                            .size(38.dp)
                            .clip(RoundedCornerShape(10.dp))
                            .background(badgeBg)
                            .border(1.dp, badgeFg.copy(alpha = 0.35f), RoundedCornerShape(10.dp))
                    ) {
                        Icon(
                            imageVector = if (isBlocked) Icons.Default.Block else Icons.Default.VerifiedUser,
                            contentDescription = null,
                            tint = badgeFg,
                            modifier = Modifier.size(19.dp)
                        )
                    }
                    Spacer(modifier = Modifier.width(12.dp))
                    Column(modifier = Modifier.weight(1f)) {
                        Text(
                            text = headline,
                            fontSize = 15.sp,
                            fontWeight = FontWeight.SemiBold,
                            color = CgTextPrimary,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis
                        )
                        if (subhead != null && headline != subhead) {
                            Text(
                                text = subhead,
                                fontSize = 12.sp,
                                color = CgTextSecondary,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis
                            )
                        }
                        if (ownerName != null) {
                            Text(
                                text = "Owner: $ownerName",
                                fontSize = 11.sp,
                                color = CgTextSecondary
                            )
                        }
                        if (companyName != null) {
                            Text(
                                text = "Business: $companyName",
                                fontSize = 11.sp,
                                color = CgTextSecondary
                            )
                        } else if (isContact) {
                            Text(
                                text = "Verified Contact",
                                fontSize = 11.sp,
                                color = CgSuccess,
                                fontWeight = FontWeight.Medium
                            )
                        }
                        if (!callerId.isNullOrBlank() && callerId != subhead) {
                            Text(
                                text = "Carrier ID: $callerId",
                                fontSize = 11.sp,
                                color = CgTextMuted
                            )
                        }
                    }
                }

                Spacer(modifier = Modifier.width(8.dp))

                Column(horizontalAlignment = Alignment.End) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Surface(
                            color = badgeBg,
                            shape = RoundedCornerShape(999.dp),
                            border = BorderStroke(1.dp, badgeFg.copy(alpha = 0.4f))
                        ) {
                            Text(
                                text = if (isBlocked) "BLOCKED" else "ALLOWED",
                                modifier = Modifier.padding(horizontal = 8.dp, vertical = 3.dp),
                                fontSize = 10.sp,
                                color = badgeFg,
                                fontWeight = FontWeight.Bold,
                                letterSpacing = 0.8.sp
                            )
                        }
                        Spacer(modifier = Modifier.width(4.dp))
                        Icon(
                            Icons.Default.MoreVert,
                            contentDescription = "Details",
                            tint = CgTextMuted,
                            modifier = Modifier.size(18.dp)
                        )
                    }
                    if (date != null) {
                        Spacer(modifier = Modifier.height(6.dp))
                        Text(
                            text = date,
                            fontSize = 11.sp,
                            color = CgTextMuted
                        )
                    }
                }
            }

            if (!callerInfo.isNullOrBlank() || callCount > 0 || (isBlocked && !reason.isNullOrBlank())) {
                Spacer(modifier = Modifier.height(10.dp))
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    if (callCount > 0) {
                        Surface(
                            color = CgOrangeContainer,
                            shape = RoundedCornerShape(999.dp),
                            border = BorderStroke(1.dp, CgOrange.copy(alpha = 0.4f))
                        ) {
                            Text(
                                text = "x$callCount",
                                modifier = Modifier.padding(horizontal = 8.dp, vertical = 2.dp),
                                fontSize = 11.sp,
                                color = CgOrangeBright,
                                fontWeight = FontWeight.Bold
                            )
                        }
                    }
                    if (!callerInfo.isNullOrBlank()) {
                        Surface(
                            color = CgSurfaceElevated,
                            shape = RoundedCornerShape(8.dp)
                        ) {
                            Text(
                                text = callerInfo,
                                modifier = Modifier.padding(horizontal = 8.dp, vertical = 3.dp),
                                fontSize = 11.sp,
                                color = CgTextSecondary,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis
                            )
                        }
                    }
                }
                if (isBlocked && !reason.isNullOrBlank()) {
                    Spacer(modifier = Modifier.height(4.dp))
                    Text(
                        text = "Reason: $reason",
                        fontSize = 11.sp,
                        color = CgError
                    )
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun CallGuardNumberDetailsSheet(
    viewModel: CallGuardViewModel,
    number: String,
    label: String? = null,
    intelResult: PhoneLookupResult? = null,
    onDismiss: () -> Unit,
    onOpenSettings: () -> Unit,
    onNavigatePrevious: (() -> Unit)? = null,
    onNavigateNext: (() -> Unit)? = null
) {
    val sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)
    val groupedLogs by viewModel.groupedCallLogs.collectAsState()

    val matchingGroups = groupedLogs.filter { PhoneHelper.isMatch(it.number, number) }
    val timeline = matchingGroups.flatMap { it.allTimestamps }.sortedDescending()

    val blacklist by viewModel.blacklist.collectAsState()
    val whitelist by viewModel.whitelist.collectAsState()

    val isInBlacklist = blacklist.any { PhoneHelper.isExactMatch(number, it.pattern) }
    val isPrefixMatch = blacklist.any { !PhoneHelper.isExactMatch(number, it.pattern) && PhoneHelper.isMatch(number, it.pattern) }
    val isInWhitelist = whitelist.any { PhoneHelper.isExactMatch(number, it.number) }
    val isGlobalSpamMatch = matchingGroups.any { it.isGlobalSpamMatch }
    val isBlockedInHistory = matchingGroups.any { it.isBlocked }

    ModalBottomSheet(
        onDismissRequest = onDismiss,
        sheetState = sheetState,
        containerColor = CgSurface,
        contentColor = CgTextPrimary,
        dragHandle = { BottomSheetDefaults.DragHandle(color = CgBorder) },
        contentWindowInsets = { WindowInsets(0) }
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .statusBarsPadding()
                .padding(bottom = 24.dp)
        ) {
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 16.dp, vertical = 4.dp),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Box(modifier = Modifier.size(44.dp)) {
                    if (onNavigatePrevious != null) {
                        IconButton(onClick = onNavigatePrevious, modifier = Modifier.align(Alignment.Center)) {
                            Icon(Icons.AutoMirrored.Filled.ArrowBack, contentDescription = "Previous", tint = CgOrange)
                        }
                    }
                }
                Text(
                    text = "CALLER DETAILS",
                    fontSize = 12.sp,
                    fontWeight = FontWeight.Bold,
                    color = CgOrange,
                    letterSpacing = 1.6.sp
                )
                Box(modifier = Modifier.size(44.dp)) {
                    if (onNavigateNext != null) {
                        IconButton(onClick = onNavigateNext, modifier = Modifier.align(Alignment.Center)) {
                            Icon(Icons.AutoMirrored.Filled.ArrowForward, contentDescription = "Next", tint = CgOrange)
                        }
                    }
                }
            }

            HorizontalDivider(color = CgBorder)

            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 18.dp, vertical = 14.dp),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Column(modifier = Modifier.weight(1f)) {
                    if (label != null && label != number) {
                        Text(
                            text = label,
                            fontSize = 14.sp,
                            fontWeight = FontWeight.SemiBold,
                            color = CgOrangeBright,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis
                        )
                    }
                    Text(
                        text = number,
                        fontSize = 20.sp,
                        fontWeight = FontWeight.Bold,
                        color = CgTextPrimary,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis
                    )
                    Spacer(modifier = Modifier.height(6.dp))

                    val (statusText, statusColor, statusBg) = when {
                        isInWhitelist -> Triple("ALLOWED (WHITELIST)", CgSuccess, CgSuccessContainer)
                        isInBlacklist -> Triple("BLOCKED (BLACKLIST)", CgError, CgErrorContainer)
                        isPrefixMatch -> Triple("BLOCKED BY PREFIX", CgError, CgErrorContainer)
                        isGlobalSpamMatch -> Triple("BLOCKED BY GLOBAL SPAM DB", CgError, CgErrorContainer)
                        isBlockedInHistory -> Triple("BLOCKED BY CALL SHIELD", CgError, CgErrorContainer)
                        else -> Triple("NO CUSTOM RULE", CgTextSecondary, CgSurfaceElevated)
                    }

                    Surface(
                        color = statusBg,
                        shape = RoundedCornerShape(999.dp),
                        border = BorderStroke(1.dp, statusColor.copy(alpha = 0.4f))
                    ) {
                        Text(
                            text = statusText,
                            modifier = Modifier.padding(horizontal = 10.dp, vertical = 3.dp),
                            fontSize = 10.sp,
                            color = statusColor,
                            fontWeight = FontWeight.Bold,
                            letterSpacing = 0.8.sp
                        )
                    }
                }

                Surface(
                    onClick = onOpenSettings,
                    color = CgOrangeContainer,
                    shape = RoundedCornerShape(12.dp),
                    border = BorderStroke(1.dp, CgOrange.copy(alpha = 0.5f))
                ) {
                    Box(modifier = Modifier.padding(10.dp)) {
                        Icon(Icons.Default.Settings, contentDescription = "Actions", tint = CgOrangeBright, modifier = Modifier.size(20.dp))
                    }
                }
            }

            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f, fill = false)
                    .padding(horizontal = 18.dp)
                    .verticalScroll(rememberScrollState())
            ) {
                if (intelResult != null) {
                    HorizontalDivider(color = CgBorder, modifier = Modifier.padding(vertical = 10.dp))
                    Text(
                        text = "SAVED DETAILS",
                        fontSize = 11.sp,
                        fontWeight = FontWeight.Bold,
                        color = CgOrange,
                        letterSpacing = 1.4.sp
                    )
                    Spacer(modifier = Modifier.height(10.dp))
                    val displayName = intelResult.manualLabel ?: intelResult.companyName ?: intelResult.ownerName ?: "Unknown"
                    CgDetailRow("Name", displayName)
                    CgDetailRow("Category", intelResult.category ?: "Unknown")
                    val risk = when {
                        intelResult.scam -> "HIGH — Scam Alert"
                        intelResult.spam -> "MEDIUM — Spam Risk"
                        else -> "LOW — Safe / Legitimate"
                    }
                    val riskColor = when {
                        intelResult.scam -> CgError
                        intelResult.spam -> CgOrangeBright
                        else -> CgSuccess
                    }
                    CgDetailRow("Risk Level", risk, valueColor = riskColor)

                    intelResult.summary?.let { summary ->
                        Spacer(modifier = Modifier.height(10.dp))
                        Text("Notes", fontSize = 11.sp, color = CgTextSecondary, fontWeight = FontWeight.SemiBold)
                        Spacer(modifier = Modifier.height(4.dp))
                        Surface(
                            color = CgBackground,
                            shape = RoundedCornerShape(10.dp),
                            border = BorderStroke(1.dp, CgBorder),
                            modifier = Modifier.fillMaxWidth()
                        ) {
                            Text(text = summary, modifier = Modifier.padding(12.dp), fontSize = 12.sp, color = CgTextPrimary)
                        }
                    }
                } else {
                    Text(
                        "No custom details saved yet. Tap the gear button to edit or classify this number.",
                        color = CgTextMuted,
                        fontSize = 12.sp,
                        modifier = Modifier.padding(vertical = 12.dp)
                    )
                }

                if (timeline.isNotEmpty()) {
                    Spacer(modifier = Modifier.height(16.dp))
                    Text(
                        text = "CALL TIMELINE (x${timeline.size})",
                        fontSize = 11.sp,
                        color = CgOrange,
                        fontWeight = FontWeight.Bold,
                        letterSpacing = 1.4.sp
                    )
                    Spacer(modifier = Modifier.height(8.dp))
                    val df = SimpleDateFormat("MMM dd, yyyy • HH:mm", Locale.getDefault())
                    timeline.take(20).forEach { ts ->
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(vertical = 4.dp),
                            verticalAlignment = Alignment.CenterVertically
                        ) {
                            Icon(Icons.Default.History, contentDescription = null, modifier = Modifier.size(14.dp), tint = CgTextMuted)
                            Spacer(modifier = Modifier.width(10.dp))
                            Text(text = df.format(Date(ts)), fontSize = 12.sp, color = CgTextSecondary)
                        }
                    }
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun CallGuardNumberActionMenu(
    viewModel: CallGuardViewModel,
    number: String,
    label: String? = null,
    intelResult: PhoneLookupResult? = null,
    onDismiss: () -> Unit,
    onAddToWhitelist: (String?) -> Unit,
    onAddToBlacklist: (String?) -> Unit,
    onRemoveFromList: () -> Unit,
    onAddToContacts: () -> Unit,
    onCall: () -> Unit,
    onEditLabel: (() -> Unit)? = null,
    removeLabel: String = "Remove from List"
) {
    val clipboardManager = LocalClipboardManager.current
    var showLabelDialog by remember { mutableStateOf<CgLabelDialogType?>(null) }
    val sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)
    val groupedLogs by viewModel.groupedCallLogs.collectAsState()
    val currentGroup = groupedLogs.find { it.number == number }
    val currentIsBlocked = currentGroup?.isBlocked ?: false

    ModalBottomSheet(
        onDismissRequest = onDismiss,
        sheetState = sheetState,
        containerColor = CgSurface,
        contentColor = CgTextPrimary,
        dragHandle = { BottomSheetDefaults.DragHandle(color = CgBorder) },
        contentWindowInsets = { WindowInsets(0) }
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .statusBarsPadding()
                .padding(bottom = 28.dp)
                .verticalScroll(rememberScrollState())
        ) {
            Column(modifier = Modifier.padding(horizontal = 18.dp, vertical = 10.dp)) {
                if (label != null && label != number) {
                    Text(text = label, fontSize = 13.sp, color = CgOrangeBright, fontWeight = FontWeight.SemiBold)
                }
                Text(text = number, fontSize = 20.sp, fontWeight = FontWeight.Bold, color = CgTextPrimary)
            }

            HorizontalDivider(color = CgBorder)

            val itemColors = ListItemDefaults.colors(
                containerColor = Color.Transparent,
                headlineColor = CgTextPrimary,
                supportingColor = CgTextSecondary,
                leadingIconColor = CgOrange
            )

            ListItem(
                colors = itemColors,
                headlineContent = { Text("Call Number") },
                leadingContent = { Icon(Icons.Default.Phone, contentDescription = null) },
                modifier = Modifier.clickable { onCall(); onDismiss() }
            )
            ListItem(
                colors = itemColors,
                headlineContent = { Text("Edit Details") },
                supportingContent = { Text("Set custom label, owner, company, and risk flags") },
                leadingContent = { Icon(Icons.Default.Edit, contentDescription = null) },
                modifier = Modifier.clickable { onEditLabel?.invoke(); onDismiss() }
            )
            ListItem(
                colors = itemColors,
                headlineContent = { Text(if (currentIsBlocked) "Mark as Allowed" else "Mark as Blocked") },
                supportingContent = { Text("Toggle the protection status for this number") },
                leadingContent = { Icon(Icons.AutoMirrored.Filled.CompareArrows, contentDescription = null) },
                modifier = Modifier.clickable {
                    viewModel.toggleNumberBlockedStatus(number, currentIsBlocked)
                    onDismiss()
                }
            )
            ListItem(
                colors = ListItemDefaults.colors(
                    containerColor = Color.Transparent,
                    headlineColor = CgError,
                    leadingIconColor = CgError
                ),
                headlineContent = { Text(removeLabel) },
                leadingContent = { Icon(Icons.Default.Delete, contentDescription = null) },
                modifier = Modifier.clickable { onRemoveFromList(); onDismiss() }
            )

            HorizontalDivider(color = CgBorder, modifier = Modifier.padding(vertical = 4.dp))

            ListItem(
                colors = ListItemDefaults.colors(
                    containerColor = Color.Transparent,
                    headlineColor = CgTextPrimary,
                    leadingIconColor = CgError
                ),
                headlineContent = { Text("Add / Move to Blacklist") },
                leadingContent = { Icon(Icons.Default.Block, contentDescription = null) },
                modifier = Modifier.clickable { showLabelDialog = CgLabelDialogType.Blacklist }
            )
            ListItem(
                colors = ListItemDefaults.colors(
                    containerColor = Color.Transparent,
                    headlineColor = CgTextPrimary,
                    leadingIconColor = CgSuccess
                ),
                headlineContent = { Text("Add / Move to Whitelist") },
                leadingContent = { Icon(Icons.Default.Check, contentDescription = null) },
                modifier = Modifier.clickable { showLabelDialog = CgLabelDialogType.Whitelist }
            )
            ListItem(
                colors = itemColors,
                headlineContent = { Text("Add to Contacts") },
                leadingContent = { Icon(Icons.Default.PersonAdd, contentDescription = null) },
                modifier = Modifier.clickable { onAddToContacts(); onDismiss() }
            )
            ListItem(
                colors = itemColors,
                headlineContent = { Text("Copy Number") },
                leadingContent = { Icon(Icons.Default.ContentCopy, contentDescription = null) },
                modifier = Modifier.clickable {
                    clipboardManager.setText(AnnotatedString(number))
                    onDismiss()
                }
            )

            if (intelResult != null) {
                HorizontalDivider(color = CgBorder, modifier = Modifier.padding(vertical = 6.dp))
                Column(modifier = Modifier.padding(horizontal = 18.dp, vertical = 8.dp)) {
                    Text("SAVED DETAILS", fontSize = 10.sp, color = CgOrange, fontWeight = FontWeight.Bold, letterSpacing = 1.4.sp)
                    Spacer(modifier = Modifier.height(6.dp))
                    val displayName = intelResult.manualLabel ?: intelResult.companyName ?: intelResult.ownerName ?: "Unknown"
                    CgDetailRow("Name", displayName)
                    CgDetailRow("Category", intelResult.category ?: "Unknown")
                }
            }
        }
    }

    if (showLabelDialog != null) {
        var labelInput by remember { mutableStateOf(if (label == number) "" else (label ?: "")) }
        AlertDialog(
            onDismissRequest = { showLabelDialog = null },
            containerColor = CgSurface,
            titleContentColor = CgTextPrimary,
            textContentColor = CgTextSecondary,
            title = { Text(if (showLabelDialog == CgLabelDialogType.Blacklist) "Blacklist Label" else "Whitelist Label") },
            text = {
                OutlinedTextField(
                    value = labelInput,
                    onValueChange = { labelInput = it },
                    label = { Text("Label (e.g., Spam, Doctor)") },
                    colors = cgTextFieldColors(),
                    modifier = Modifier.fillMaxWidth()
                )
            },
            confirmButton = {
                Button(
                    onClick = {
                        val finalLabel = labelInput.trim().ifEmpty { null }
                        if (showLabelDialog == CgLabelDialogType.Blacklist) onAddToBlacklist(finalLabel)
                        else onAddToWhitelist(finalLabel)
                        showLabelDialog = null
                        onDismiss()
                    },
                    colors = ButtonDefaults.buttonColors(containerColor = CgOrange, contentColor = CgBackground)
                ) { Text("Confirm", fontWeight = FontWeight.Bold) }
            },
            dismissButton = {
                TextButton(onClick = {
                    if (showLabelDialog == CgLabelDialogType.Blacklist) onAddToBlacklist(null)
                    else onAddToWhitelist(null)
                    showLabelDialog = null
                    onDismiss()
                }) { Text("Skip", color = CgTextSecondary) }
            }
        )
    }
}

enum class CgLabelDialogType { Blacklist, Whitelist }

@Composable
fun CallGuardEditDetailsDialog(
    number: String,
    initialIntel: PhoneLookupResult?,
    onDismiss: () -> Unit,
    onConfirm: (String, PhoneLookupResult) -> Unit
) {
    var currentNumber by remember { mutableStateOf(number) }
    var manualLabel by remember { mutableStateOf(initialIntel?.manualLabel ?: "") }
    var ownerName by remember { mutableStateOf(initialIntel?.ownerName ?: "") }
    var companyName by remember { mutableStateOf(initialIntel?.companyName ?: "") }
    var category by remember { mutableStateOf(initialIntel?.category ?: "Unknown") }
    var summary by remember { mutableStateOf(initialIntel?.summary ?: "") }
    var accuracy by remember { mutableStateOf(initialIntel?.accuracy?.toString() ?: "80") }

    var isSpam by remember { mutableStateOf(initialIntel?.spam ?: false) }
    var isScam by remember { mutableStateOf(initialIntel?.scam ?: false) }
    var isDebt by remember { mutableStateOf(initialIntel?.debtCollector ?: false) }
    var isTelemarketer by remember { mutableStateOf(initialIntel?.telemarketer ?: false) }

    var evidence by remember { mutableStateOf(initialIntel?.evidence?.joinToString(", ") ?: "") }
    var sources by remember { mutableStateOf(initialIntel?.sources?.joinToString(", ") ?: "") }

    Dialog(
        onDismissRequest = onDismiss,
        properties = DialogProperties(usePlatformDefaultWidth = false)
    ) {
        Surface(
            modifier = Modifier
                .fillMaxSize()
                .padding(16.dp),
            shape = RoundedCornerShape(16.dp),
            color = CgSurface,
            border = BorderStroke(1.dp, CgBorder)
        ) {
            Column(modifier = Modifier.padding(20.dp)) {
                Text(
                    text = "EDIT CALLER DETAILS",
                    fontSize = 12.sp,
                    fontWeight = FontWeight.Bold,
                    color = CgOrange,
                    letterSpacing = 1.6.sp
                )
                Spacer(modifier = Modifier.height(14.dp))

                Column(
                    modifier = Modifier
                        .weight(1f)
                        .verticalScroll(rememberScrollState()),
                    verticalArrangement = Arrangement.spacedBy(10.dp)
                ) {
                    OutlinedTextField(
                        value = manualLabel,
                        onValueChange = { manualLabel = it },
                        label = { Text("Display Label (Manual Override)") },
                        colors = cgTextFieldColors(),
                        modifier = Modifier.fillMaxWidth()
                    )
                    OutlinedTextField(
                        value = currentNumber,
                        onValueChange = { currentNumber = it },
                        label = { Text("Phone Number / Pattern") },
                        colors = cgTextFieldColors(),
                        modifier = Modifier.fillMaxWidth()
                    )
                    HorizontalDivider(color = CgBorder, modifier = Modifier.padding(vertical = 4.dp))
                    OutlinedTextField(
                        value = ownerName,
                        onValueChange = { ownerName = it },
                        label = { Text("Owner Name") },
                        colors = cgTextFieldColors(),
                        modifier = Modifier.fillMaxWidth()
                    )
                    OutlinedTextField(
                        value = companyName,
                        onValueChange = { companyName = it },
                        label = { Text("Company Name") },
                        colors = cgTextFieldColors(),
                        modifier = Modifier.fillMaxWidth()
                    )
                    OutlinedTextField(
                        value = category,
                        onValueChange = { category = it },
                        label = { Text("Category (e.g. Marketing, Government)") },
                        colors = cgTextFieldColors(),
                        modifier = Modifier.fillMaxWidth()
                    )
                    OutlinedTextField(
                        value = accuracy,
                        onValueChange = { accuracy = it },
                        label = { Text("Confidence (0–100)") },
                        colors = cgTextFieldColors(),
                        modifier = Modifier.fillMaxWidth()
                    )

                    HorizontalDivider(color = CgBorder, modifier = Modifier.padding(vertical = 4.dp))
                    Text("RISK FLAGS", fontSize = 11.sp, fontWeight = FontWeight.Bold, color = CgOrange, letterSpacing = 1.4.sp)

                    CgRiskToggle("Spam Alert", isSpam) { isSpam = it }
                    CgRiskToggle("Scam Alert", isScam) { isScam = it }
                    CgRiskToggle("Debt Collector", isDebt) { isDebt = it }
                    CgRiskToggle("Telemarketer", isTelemarketer) { isTelemarketer = it }

                    HorizontalDivider(color = CgBorder, modifier = Modifier.padding(vertical = 4.dp))
                    OutlinedTextField(
                        value = summary,
                        onValueChange = { summary = it },
                        label = { Text("Summary / Notes") },
                        colors = cgTextFieldColors(),
                        modifier = Modifier
                            .fillMaxWidth()
                            .height(110.dp),
                        minLines = 3
                    )
                    OutlinedTextField(
                        value = evidence,
                        onValueChange = { evidence = it },
                        label = { Text("Evidence (comma separated)") },
                        colors = cgTextFieldColors(),
                        modifier = Modifier.fillMaxWidth()
                    )
                    OutlinedTextField(
                        value = sources,
                        onValueChange = { sources = it },
                        label = { Text("Sources (comma separated)") },
                        colors = cgTextFieldColors(),
                        modifier = Modifier.fillMaxWidth()
                    )
                }

                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(top = 14.dp),
                    horizontalArrangement = Arrangement.End
                ) {
                    TextButton(onClick = onDismiss) { Text("Cancel", color = CgTextSecondary) }
                    Spacer(modifier = Modifier.width(8.dp))
                    Button(
                        onClick = {
                            val result = PhoneLookupResult(
                                phoneNumber = currentNumber,
                                manualLabel = manualLabel.ifBlank { null },
                                ownerName = ownerName.ifBlank { null },
                                companyName = companyName.ifBlank { null },
                                category = category.ifBlank { "Unknown" },
                                accuracy = accuracy.toDoubleOrNull()?.let {
                                    if (it <= 1.0 && it > 0) (it * 100).toInt() else it.toInt()
                                }?.coerceIn(0, 100) ?: 0,
                                spam = isSpam,
                                scam = isScam,
                                debtCollector = isDebt,
                                telemarketer = isTelemarketer,
                                summary = summary.ifBlank { null },
                                evidence = evidence.split(",").map { it.trim() }.filter { it.isNotBlank() },
                                sources = sources.split(",").map { it.trim() }.filter { it.isNotBlank() },
                                lastVerified = "Manual Edit",
                                lookupDate = System.currentTimeMillis()
                            )
                            onConfirm(number, result)
                        },
                        colors = ButtonDefaults.buttonColors(containerColor = CgOrange, contentColor = CgBackground)
                    ) { Text("Save Details", fontWeight = FontWeight.Bold) }
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun CallGuardSecuritySheet(
    viewModel: CallGuardViewModel,
    onDismiss: () -> Unit
) {
    val settings by viewModel.settings.collectAsState()
    val perms by viewModel.permissions.collectAsState()
    val suggestions by viewModel.securitySuggestions.collectAsState()
    val dateFormatter = SimpleDateFormat("MMM dd, HH:mm", Locale.getDefault())
    val sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)

    ModalBottomSheet(
        onDismissRequest = onDismiss,
        sheetState = sheetState,
        containerColor = CgSurface,
        contentColor = CgTextPrimary,
        dragHandle = { BottomSheetDefaults.DragHandle(color = CgBorder) },
        contentWindowInsets = { WindowInsets(0) }
    ) {
        LazyColumn(
            modifier = Modifier
                .fillMaxWidth()
                .statusBarsPadding()
                .padding(bottom = 28.dp),
            contentPadding = PaddingValues(horizontal = 20.dp, vertical = 8.dp),
            verticalArrangement = Arrangement.spacedBy(14.dp)
        ) {
            item {
                Column {
                    Text(
                        "SECURITY OUTLOOK",
                        fontSize = 11.sp,
                        fontWeight = FontWeight.Bold,
                        color = CgOrange,
                        letterSpacing = 1.6.sp
                    )
                    Spacer(modifier = Modifier.height(4.dp))
                    Text(
                        "Call Shield Posture",
                        fontSize = 20.sp,
                        fontWeight = FontWeight.Bold,
                        color = CgTextPrimary
                    )
                    Text(
                        "Live overview of active call screening rules, backups, and threat signals.",
                        fontSize = 12.sp,
                        color = CgTextSecondary
                    )
                }
            }

            item {
                Card(
                    shape = RoundedCornerShape(14.dp),
                    colors = CardDefaults.cardColors(containerColor = CgBackground),
                    border = BorderStroke(1.dp, CgBorder)
                ) {
                    Column(modifier = Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                        val backupStatus = when {
                            !settings.autoLocalBackupEnabled -> "Disabled"
                            !perms.storageGranted -> "Permission Needed"
                            else -> "Active (Daily)"
                        }
                        val backupColor = when {
                            !settings.autoLocalBackupEnabled -> CgTextMuted
                            !perms.storageGranted -> CgOrangeBright
                            else -> CgSuccess
                        }
                        CgMetricRow("Call Screening Role", if (perms.callScreeningRoleGranted) "Active" else "Not Set", if (perms.callScreeningRoleGranted) CgSuccess else CgOrangeBright)
                        CgMetricRow("Local Daily Backup", backupStatus, backupColor)
                        CgMetricRow(
                            "Last Local Backup",
                            if (settings.lastLocalBackupTime == 0L) "Never" else dateFormatter.format(Date(settings.lastLocalBackupTime))
                        )
                        val isSpamActive = settings.enabledDictionaries.contains("global")
                        CgMetricRow(
                            "Global Spam Database",
                            if (isSpamActive) "Active" else "Disabled",
                            if (isSpamActive) CgSuccess else CgTextMuted
                        )
                        if (isSpamActive) {
                            CgMetricRow(
                                "Last Spam Sync",
                                if (settings.lastSyncTime == 0L) "Pending" else dateFormatter.format(Date(settings.lastSyncTime))
                            )
                        }
                    }
                }
            }

            item {
                Text("ACTIVE SHIELDS", fontSize = 11.sp, fontWeight = FontWeight.Bold, color = CgOrange, letterSpacing = 1.4.sp)
                Spacer(modifier = Modifier.height(8.dp))
                Card(
                    shape = RoundedCornerShape(14.dp),
                    colors = CardDefaults.cardColors(containerColor = CgBackground),
                    border = BorderStroke(1.dp, CgBorder)
                ) {
                    Column(modifier = Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                        CgShieldStatusRow("Manual Blacklist Enforced", settings.blacklistEnabled)
                        CgShieldStatusRow("Manual Whitelist Enforced", settings.whitelistEnabled)
                        CgShieldStatusRow("Unknown ID Blocking", settings.blockUnknown)
                        CgShieldStatusRow("Strict Contact-Only Mode", settings.allowOnlyContacts)
                        CgShieldStatusRow("International Blocking", settings.blockInternational)
                        CgShieldStatusRow("Daily Local Backup", settings.autoLocalBackupEnabled && perms.storageGranted)
                    }
                }
            }

            val recommendations = buildList {
                if (!perms.callScreeningRoleGranted && perms.callScreeningRoleAvailable) add("Set xPrivacyGuard as your Call Screening app so incoming calls can be filtered silently.")
                if (!settings.blacklistEnabled) add("Enable Blacklist to enforce your manual block rules.")
                if (!settings.whitelistEnabled) add("Enable Whitelist so trusted numbers always bypass screening.")
                if (!settings.blockUnknown) add("Enable 'Block Unknown ID' to reject restricted/hidden callers.")
                if (!settings.blockInternational) add("Enable International Blocking to stop overseas spam.")
                if (settings.enabledDictionaries.isEmpty()) add("Enable Global Spam Database for 2,000+ FCC & community rules.")
                if (settings.autoLocalBackupEnabled && !perms.storageGranted) add("Grant Storage Access so daily local backups can run automatically.")
            }

            if (recommendations.isNotEmpty()) {
                item {
                    Text("RECOMMENDATIONS", fontSize = 11.sp, fontWeight = FontWeight.Bold, color = CgOrangeBright, letterSpacing = 1.4.sp)
                    Spacer(modifier = Modifier.height(8.dp))
                    Card(
                        shape = RoundedCornerShape(14.dp),
                        colors = CardDefaults.cardColors(containerColor = CgOrangeContainer.copy(alpha = 0.55f)),
                        border = BorderStroke(1.dp, CgOrange.copy(alpha = 0.35f))
                    ) {
                        Column(modifier = Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                            recommendations.forEach { rec ->
                                Row(verticalAlignment = Alignment.Top) {
                                    Icon(Icons.Default.Info, contentDescription = null, tint = CgOrangeBright, modifier = Modifier.size(16.dp).padding(top = 2.dp))
                                    Spacer(modifier = Modifier.width(8.dp))
                                    Text(rec, fontSize = 12.sp, color = CgTextPrimary)
                                }
                            }
                        }
                    }
                }
            }

            if (suggestions.isNotEmpty()) {
                item {
                    Text("RECENT THREATS ALLOWED", fontSize = 11.sp, fontWeight = FontWeight.Bold, color = CgError, letterSpacing = 1.4.sp)
                }
                items(suggestions) { threat ->
                    Card(
                        shape = RoundedCornerShape(12.dp),
                        colors = CardDefaults.cardColors(containerColor = CgErrorContainer.copy(alpha = 0.6f)),
                        border = BorderStroke(1.dp, CgError.copy(alpha = 0.35f))
                    ) {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(12.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.SpaceBetween
                        ) {
                            Column(modifier = Modifier.weight(1f)) {
                                Text(threat.headline, fontSize = 14.sp, fontWeight = FontWeight.Bold, color = CgTextPrimary)
                                Text(threat.formattedInfo ?: "High Risk Caller", fontSize = 11.sp, color = CgError)
                            }
                            Button(
                                onClick = {
                                    viewModel.addToBlacklist(threat.number, threat.headline)
                                    onDismiss()
                                },
                                colors = ButtonDefaults.buttonColors(containerColor = CgError, contentColor = Color.White),
                                contentPadding = PaddingValues(horizontal = 12.dp, vertical = 4.dp),
                                shape = RoundedCornerShape(8.dp)
                            ) { Text("BLOCK", fontSize = 11.sp, fontWeight = FontWeight.Bold) }
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun CgDetailRow(label: String, value: String, valueColor: Color = CgTextSecondary) {
    Row(modifier = Modifier.fillMaxWidth().padding(vertical = 3.dp)) {
        Text(text = "$label: ", fontSize = 12.sp, fontWeight = FontWeight.SemiBold, color = CgTextPrimary)
        Text(text = value, fontSize = 12.sp, color = valueColor)
    }
}

@Composable
private fun CgMetricRow(label: String, value: String, valueColor: Color = CgTextPrimary) {
    Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
        Text(label, fontSize = 12.sp, color = CgTextSecondary)
        Text(value, fontSize = 12.sp, fontWeight = FontWeight.SemiBold, color = valueColor)
    }
}

@Composable
private fun CgShieldStatusRow(label: String, isActive: Boolean) {
    Row(
        modifier = Modifier.fillMaxWidth(),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.SpaceBetween
    ) {
        Text(label, fontSize = 13.sp, color = CgTextPrimary)
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(
                text = if (isActive) "ACTIVE" else "OFF",
                fontSize = 10.sp,
                fontWeight = FontWeight.Bold,
                color = if (isActive) CgSuccess else CgTextMuted,
                letterSpacing = 0.8.sp
            )
            Spacer(modifier = Modifier.width(6.dp))
            Icon(
                imageVector = if (isActive) Icons.Default.CheckCircle else Icons.Default.Cancel,
                contentDescription = null,
                tint = if (isActive) CgSuccess else CgTextMuted,
                modifier = Modifier.size(16.dp)
            )
        }
    }
}

@Composable
private fun CgRiskToggle(label: String, checked: Boolean, onCheckedChange: (Boolean) -> Unit) {
    Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically
    ) {
        Text(label, fontSize = 13.sp, color = CgTextPrimary)
        Switch(checked = checked, onCheckedChange = onCheckedChange, colors = cgSwitchColors())
    }
}
