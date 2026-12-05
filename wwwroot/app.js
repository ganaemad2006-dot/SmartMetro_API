const API_BASE = window.location.protocol === 'file:' ? 'http://localhost:5076' : window.location.origin;

let currentUser = null;
let allStations = [];
let staffStations = [];
let metroLines = [];
let allTickets = [];
let allUsers = [];
let formHandler = null;
let adminSetupMode = false;
let loginRole = 'Passenger';

function pickLoginRole(role) {
    loginRole = role;
    document.querySelectorAll('#loginRoles .r-pill').forEach(b => b.classList.toggle('active', b.dataset.role === role));
    document.getElementById('loginErr').style.display = 'none';
    
    document.getElementById('registerLink').style.display = role === 'Passenger' ? '' : 'none';
}

async function checkAdminSetup() {
    try {
        const res = await fetch(`${API_BASE}/api/Metro/setup-needed`);
        const data = await res.json();
        document.getElementById('adminSetupLink').style.display = data.needed ? 'block' : 'none';
    } catch { }
}

function openRegister(asAdmin) {
    adminSetupMode = asAdmin;
    document.getElementById('regTitle').innerText = asAdmin ? 'Create Admin' : 'Create Account';
    document.getElementById('regSub').innerText = asAdmin
        ? 'This is the first administrator account of the system.'
        : 'Join Cairo Smart Metro and start travelling smarter.';
    flipToRegister(true);
}

function pickAvatar() {
    document.getElementById('avatarInput').click();
}
let currentRoutePreview = null;
let activeFawryCode = '';

function openMapModal() {
    document.getElementById('mapModal').classList.add('open');
}

function closeMapModal() {
    document.getElementById('mapModal').classList.remove('open');
}

function onStartSearchInput() {
    const val = document.getElementById('searchStartInput').value;
    filterStationSelect('wizStart', val);
}

function onEndSearchInput() {
    const val = document.getElementById('searchEndInput').value;
    filterStationSelect('wizEnd', val);
}

function onStaffSearchInput() {
    const val = document.getElementById('staffSearchInput').value;
    filterStaffStations(val);
}

document.addEventListener('DOMContentLoaded', () => {
    checkAdminSetup();
    const userMenu = document.getElementById('userMenu');
    if (userMenu) userMenu.addEventListener('click', (e) => e.stopPropagation());
    const modalInner = document.getElementById('mapModalInner');
    if (modalInner) {
        modalInner.addEventListener('click', (e) => e.stopPropagation());
    }
    const chatInput = document.getElementById('chatInput');
    if (chatInput) {
        chatInput.addEventListener('keydown', (e) => {
            if (e.key === 'Enter') {
                e.preventDefault();
                sendChat();
            }
        });
    }
});

function toast(msg, err = false) {
    const t = document.getElementById('toast');
    t.style.borderLeftColor = err ? '#f87171' : '#F5A524';
    t.innerText = msg;
    t.style.display = 'block';
    setTimeout(() => t.style.display = 'none', 4000);
}

function showScreen(id) {
    document.querySelectorAll('.screen').forEach(s => s.classList.remove('active'));
    document.getElementById(id).classList.add('active');
}

function flipToRegister(toReg) {
    document.getElementById('loginErr').style.display = 'none';
    document.getElementById('regErr').style.display = 'none';
    const stage = document.getElementById('authStage');
    stage.classList.add('flipping');
    setTimeout(() => stage.classList.toggle('register-mode', toReg), 120);
    setTimeout(() => stage.classList.remove('flipping'), 750);
}
function esc(value) {
    return String(value ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
}

async function api(path, method = 'GET', body) {
    try {
        const options = { method };
        if (body !== undefined) {
            options.headers = { 'Content-Type': 'application/json' };
            options.body = JSON.stringify(body);
        }
        const res = await fetch(`${API_BASE}/api/${path}`, options);
        const text = await res.text();
        let data = {};
        try { data = text ? JSON.parse(text) : {}; } catch { data = { message: text }; }

        if (res.ok) return data;
        if (res.status === 401) {
            logout();
            toast('Your session ended. Please sign in again.', true);
        } else {
            toast(data.message || (res.status === 403 ? 'You do not have permission for this action.' : `Error (${res.status})`), true);
        }
    } catch {
        toast('We could not reach the server.', true);
    }
    return null;
}

async function parseResponse(res) {
    const text = await res.text();
    try { return JSON.parse(text); }
    catch { return { message: text || `Error (${res.status})` }; }
}

async function handleRegister(e) {
    e.preventDefault();
    const errBox = document.getElementById('regErr');
    errBox.style.display = 'none';
    try {
        const res = await fetch(`${API_BASE}/api/Metro/${adminSetupMode ? 'setup-admin' : 'register'}`, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({
                fullName: document.getElementById('regName').value,
                email: document.getElementById('regEmail').value,
                passwordHash: document.getElementById('regPass').value,
                securityQuestion: document.getElementById('regQuestion').value,
                securityAnswer: document.getElementById('regAnswer').value
            })
        });
        const data = await parseResponse(res);
        if (!res.ok) {
            errBox.innerText = data.message || 'We could not create your account. Please check your details and try again.';
            errBox.style.display = 'block';
            return;
        }
        currentUser = {
            userId: data.userId,
            fullName: data.fullName,
            role: data.role,
            cardId: data.cardId,
            balance: data.balance ?? 50,
            subscription: null
        };
        if (adminSetupMode) {
            adminSetupMode = false;
            document.getElementById('adminSetupLink').style.display = 'none';
            flipToRegister(false);
        }
        e.target.reset();
        enterPortal();
    } catch {
        errBox.innerText = 'We could not reach the server. Check your connection and try again.';
        errBox.style.display = 'block';
    }
}

async function handleLogin(e) {
    e.preventDefault();
    const errBox = document.getElementById('loginErr');
    errBox.style.display = 'none';
    try {
        const res = await fetch(`${API_BASE}/api/Metro/login`, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({
                email: document.getElementById('loginEmail').value,
                passwordHash: document.getElementById('loginPass').value
            })
        });
        const data = await parseResponse(res);
        if (!res.ok) {
            errBox.innerText = data.message || 'The email or password is incorrect.';
            errBox.style.display = 'block';
            return;
        }
        if (data.role !== loginRole) {
            await fetch(`${API_BASE}/api/Metro/logout`, { method: 'POST' });
            errBox.innerText = `This account type is ${data.role}. Choose "${data.role}" above and sign in again.`;
            errBox.style.display = 'block';
            return;
        }
        e.target.reset();
        currentUser = {
            userId: data.userId,
            fullName: data.fullName,
            role: data.role,
            cardId: data.cardId,
            balance: data.balance ?? 50,
            subscription: data.subscription || null,
            permissions: data.permissions || {}
        };
        enterPortal();
    } catch {
        errBox.innerText = 'We could not reach the server. Check your connection and try again.';
        errBox.style.display = 'block';
    }
}

async function enterPortal() {
    if (currentUser.role === 'Staff' || currentUser.role === 'Admin') {
        openConsole();
    } else {
        await fetchStations();
        document.getElementById('pUserName').innerText = (currentUser.fullName || '').trim().split(' ')[0];
        renderAvatar();
        document.getElementById('pBalance').innerText = Number(currentUser.balance).toFixed(2);
        document.getElementById('wCardId').innerText = currentUser.cardId;
        const hs = document.getElementById('heroStations');
        if (hs) hs.innerText = allStations.length;
        updateSubscriptionBanner();
        showPassengerView('home');
        showScreen('screen-passenger');
        toast(`Welcome back, ${currentUser.fullName}`);
    }
}

function logout() {
    if (currentUser) fetch(`${API_BASE}/api/Metro/logout`, { method: 'POST' }).catch(() => { });
    currentUser = null;
    staffStations = [];
    allTickets = [];
    allUsers = [];
    ['allTicketsList', 'usersList', 'staffStationsContainer', 'linesList'].forEach(id => document.getElementById(id).innerHTML = '');
    document.getElementById('gateCodeInput').value = '';
    document.getElementById('gateResultBox').style.display = 'none';
    closeForm();
    document.getElementById('chatPopup').style.display = 'none';
    document.getElementById('userMenu').classList.remove('open');
    showScreen('screen-auth');
}

async function fetchStations() {
    const res = await fetch(`${API_BASE}/api/Metro/stations`);
    allStations = await res.json();
}

function updateSubscriptionBanner() {
    const banner = document.getElementById('activeSubBanner');
    if (currentUser.subscription && currentUser.subscription.remainingTrips > 0) {
        banner.style.display = 'block';
        banner.innerText = `Active pass: ${currentUser.subscription.planName} plan, ${currentUser.subscription.remainingTrips} trips remaining.`;
    } else {
        banner.style.display = 'none';
    }
}

function showPassengerView(view) {
    document.querySelectorAll('#screen-passenger .subview').forEach(v => v.classList.remove('active'));
    document.getElementById('p-view-' + view).classList.add('active');
    document.querySelectorAll('#screen-passenger .nav-btn').forEach(b => b.classList.remove('active'));
    const navBtn = document.getElementById('nav-' + view);
    if (navBtn) navBtn.classList.add('active');
    if (view === 'wallet') refreshFawryPreview();
}

function renderStationOptions(selectId, list) {
    const sel = document.getElementById(selectId);
    sel.innerHTML = list.map(s => `<option value="${s.stationId}">[Line ${s.lineNumber}] ${esc(s.stationName)}</option>`).join('');
}

function filterStationSelect(selectId, query) {
    const q = query.trim().toLowerCase();
    const filtered = allStations.filter(s => s.stationName.toLowerCase().includes(q) || (`line ${s.lineNumber}`).includes(q));
    renderStationOptions(selectId, filtered);
    previewRoute();
}

function openBookingWizard() {
    if (allStations.length < 2) return toast('Stations are not available right now. Please try again shortly.', true);
    renderStationOptions('wizStart', allStations);
    renderStationOptions('wizEnd', allStations);
    if (allStations.length > 10) document.getElementById('wizEnd').selectedIndex = 10;

    selectTripType('OneWay');
    selectPayMethod('Wallet');
    setWizardStep(1);
    showPassengerView('wizard');
    previewRoute();
}

async function previewRoute() {
    const id1 = parseInt(document.getElementById('wizStart').value);
    const id2 = parseInt(document.getElementById('wizEnd').value);
    const box = document.getElementById('liveRouteInfo');
    if (!id1 || !id2 || id1 === id2) {
        box.style.display = 'none';
        currentRoutePreview = null;
        return;
    }
    const res = await fetch(`${API_BASE}/api/Metro/route-preview?startId=${id1}&endId=${id2}`);
    if (res.ok) {
        currentRoutePreview = await res.json();
        box.style.display = 'block';
        showRoutePhotos(id1, id2);
        box.innerHTML = `<strong>Your route:</strong> ${esc(currentRoutePreview.transferNote)} (${currentRoutePreview.stops} stops, about ${currentRoutePreview.estMinutes} min)`;
    }
}

function selectTripType(type) {
    document.getElementById('wizTripType').value = type;
    document.getElementById('optOneWay').classList.toggle('selected', type === 'OneWay');
    document.getElementById('optRoundTrip').classList.toggle('selected', type === 'RoundTrip');
}

function selectPayMethod(method) {
    document.getElementById('wizPayMethod').value = method;
    document.getElementById('payOptWallet').classList.toggle('selected', method === 'Wallet');
    document.getElementById('payOptVisa').classList.toggle('selected', method === 'Visa');
    document.getElementById('payOptSub').classList.toggle('selected', method === 'Subscription');
    document.getElementById('visaFields').style.display = method === 'Visa' ? 'block' : 'none';
}

function setWizardStep(step) {
    [1, 2, 3].forEach(i => {
        document.getElementById('w-step-' + i).classList.toggle('active', i === step);
        const ind = document.getElementById('st-ind-' + i);
        ind.classList.remove('active', 'done');
        if (i < step) ind.classList.add('done');
        if (i === step) ind.classList.add('active');
    });
}

async function goToStep2() {
    const id1 = parseInt(document.getElementById('wizStart').value);
    const id2 = parseInt(document.getElementById('wizEnd').value);
    if (!id1 || !id2 || id1 === id2) return toast('Choose two different stations to continue.', true);

    if (!currentRoutePreview) await previewRoute();

    const st1 = allStations.find(s => s.stationId === id1);
    const st2 = allStations.find(s => s.stationId === id2);
    const isRound = document.getElementById('wizTripType').value === 'RoundTrip';
    const totalFare = isRound ? currentRoutePreview.baseFare * 2 : currentRoutePreview.baseFare;

    document.getElementById('sumRoute').innerText = `${st1.stationName} to ${st2.stationName}`;
    document.getElementById('sumTransfer').innerText = currentRoutePreview.transferStation;
    document.getElementById('sumType').innerText = isRound ? 'Round-trip (outbound and return)' : 'One-way ticket';
    document.getElementById('sumStops').innerText = `${currentRoutePreview.stops} stops, about ${currentRoutePreview.estMinutes} min`;
    document.getElementById('sumFare').innerText = `${totalFare}.00 EGP`;
    document.getElementById('walletSubText').innerText = `Balance: ${Number(currentUser.balance).toFixed(2)} EGP`;
    document.getElementById('subPayText').innerText = currentUser.subscription
        ? `${currentUser.subscription.remainingTrips} trips left`
        : 'No active pass';

    setWizardStep(2);
}

async function confirmAndPayTicket() {
    const payMethod = document.getElementById('wizPayMethod').value;
    const res = await fetch(`${API_BASE}/api/Metro/book-trip`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
            userId: currentUser.userId,
            startStationId: parseInt(document.getElementById('wizStart').value),
            endStationId: parseInt(document.getElementById('wizEnd').value),
            tripType: document.getElementById('wizTripType').value,
            paymentMethod: payMethod,
            visaNumber: document.getElementById('visaNum').value
        })
    });
    const data = await parseResponse(res);
    if (!res.ok) return toast(data.message || 'Payment could not be completed. Please try again.', true);

    currentUser.balance = data.remainingBalance;
    document.getElementById('pBalance').innerText = Number(currentUser.balance).toFixed(2);

    if (payMethod === 'Subscription' && currentUser.subscription) {
        const used = document.getElementById('wizTripType').value === 'RoundTrip' ? 2 : 1;
        currentUser.subscription.remainingTrips = Math.max(0, currentUser.subscription.remainingTrips - used);
        updateSubscriptionBanner();
    }

    document.getElementById('finalRoute').innerText = `${data.from} to ${data.to}`;
    document.getElementById('finalBadge').innerText = `${data.tripType}, paid with ${data.paymentMethod}`;
    document.getElementById('finalTransfer').innerText = data.transferNote;
    document.getElementById('finalQrImg').src = `https://api.qrserver.com/v1/create-qr-code/?size=145x145&data=${encodeURIComponent(data.ticketQr)}`;
    document.getElementById('finalQrCode').innerText = data.ticketQr;
    document.getElementById('finalRemaining').innerText = `Paid ${data.farePaid} EGP. Wallet balance: ${Number(data.remainingBalance).toFixed(2)} EGP`;

    setWizardStep(3);
    toast('Your ticket is ready.');
}

async function openMyTickets() {
    showPassengerView('tickets');
    const box = document.getElementById('ticketsHistoryList');
    box.innerHTML = '<p class="muted-text">Loading your tickets...</p>';

    const res = await fetch(`${API_BASE}/api/Metro/my-tickets/${currentUser.userId}`);
    const tickets = await res.json();

    if (!tickets.length) {
        box.innerHTML = '<p class="muted-text">You have no tickets yet. Choose Book a Trip to buy your first one.</p>';
        return;
    }

    box.innerHTML = tickets.map(t => `
        <div class="ticket-row">
            <div>
                <strong style="font-size:1rem;">${esc(t.from)} to ${esc(t.to)}</strong>
                <div class="muted-text" style="font-size:0.8rem; margin-top:3px;">
                    ${t.tripType}, ${t.fareAmount} EGP, ${t.date}
                </div>
                <div style="font-family:monospace; color:#FFC25C; font-size:0.88rem; margin-top:4px;">
                    Ticket code ${t.ticketCode} (${t.remainingUses} uses left)
                </div>
            </div>
            <div style="display:flex; align-items:center; gap:12px;">
                <span class="${t.status === 'Active' ? 'badge-active' : 'badge-used'}">${t.status}</span>
                <img src="https://api.qrserver.com/v1/create-qr-code/?size=64x64&data=${encodeURIComponent(t.ticketCode)}" style="background:#fff; padding:4px; border-radius:6px;" alt="QR">
            </div>
        </div>
    `).join('');
}

async function buySubscription(planName) {
    const res = await fetch(`${API_BASE}/api/Metro/subscriptions/buy`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ userId: currentUser.userId, planName })
    });
    const data = await parseResponse(res);
    if (!res.ok) return toast(data.message || 'The pass could not be activated. Please try again.', true);

    currentUser.balance = data.newBalance;
    currentUser.subscription = data.subscription;
    document.getElementById('pBalance').innerText = Number(currentUser.balance).toFixed(2);
    updateSubscriptionBanner();
    toast(`Your ${planName} pass is now active.`);
    showPassengerView('home');
}

function generateFawryCode(amount) {
    const cleanAmt = Math.max(5, parseInt(amount || 100, 10));
    const randDigits = Math.floor(100000 + Math.random() * 900000);
    return `FW-${cleanAmt}-${randDigits}`;
}

function refreshFawryPreview() {
    const method = document.getElementById('topupMethod').value;
    if (method !== 'Fawry') return;

    const amount = parseFloat(document.getElementById('topupAmount').value) || 0;
    const phoneOrRef = document.getElementById('fawryRef').value.trim();

    if (!activeFawryCode) {
        activeFawryCode = generateFawryCode(amount);
    } else {
        const parts = activeFawryCode.split('-');
        const suffix = parts[2] || Math.floor(100000 + Math.random() * 900000);
        activeFawryCode = `FW-${Math.max(5, Math.round(amount || 100))}-${suffix}`;
    }

    const qrPayload = JSON.stringify({
        provider: 'Fawry',
        cardId: currentUser ? currentUser.cardId : null,
        code: activeFawryCode,
        amount,
        ref: phoneOrRef || null
    });

    document.getElementById('fawryLiveCode').innerText = activeFawryCode;
    document.getElementById('fawryLiveAmount').innerText = `Amount: ${Number(amount).toFixed(2)} EGP`;
    document.getElementById('fawryLiveQrImg').src =
        `https://api.qrserver.com/v1/create-qr-code/?size=125x125&data=${encodeURIComponent(qrPayload)}`;
}

function selectTopupMethod(method) {
    document.getElementById('topupMethod').value = method;
    document.getElementById('topupOptFawry').classList.toggle('selected', method === 'Fawry');
    document.getElementById('topupOptVisa').classList.toggle('selected', method === 'Visa');
    document.getElementById('topupOptInstapay').classList.toggle('selected', method === 'InstaPay');

    document.getElementById('topupFieldsFawry').style.display = method === 'Fawry' ? 'block' : 'none';
    document.getElementById('topupFieldsVisa').style.display = method === 'Visa' ? 'block' : 'none';
    document.getElementById('topupFieldsInstapay').style.display = method === 'InstaPay' ? 'block' : 'none';

    if (method === 'Fawry') {
        activeFawryCode = generateFawryCode(document.getElementById('topupAmount').value);
        refreshFawryPreview();
    }
}

function setTopupAmount(val) {
    document.getElementById('topupAmount').value = val;
    refreshFawryPreview();
}

async function rechargeMyCard() {
    const amount = parseFloat(document.getElementById('topupAmount').value);
    const method = document.getElementById('topupMethod').value;

    if (!amount || amount < 5) {
        return toast('The minimum top-up is 5 EGP.', true);
    }

    if (method === 'Fawry') {
        if (!activeFawryCode) activeFawryCode = generateFawryCode(amount);
    } else if (method === 'Visa') {
        const card = document.getElementById('topupVisaNum').value.trim();
        if (!card) return toast('Enter your card number to continue.', true);
    } else if (method === 'InstaPay') {
        const handle = document.getElementById('instapayHandle').value.trim();
        if (!handle) return toast('Enter your InstaPay address or mobile number to continue.', true);
    }

    const res = await fetch(`${API_BASE}/api/Metro/cards/${currentUser.cardId}/recharge`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(amount)
    });
    const data = await parseResponse(res);
    if (!res.ok) return toast(data.message || 'The top-up could not be completed. Please try again.', true);

    currentUser.balance = data.newBalance;
    document.getElementById('pBalance').innerText = Number(currentUser.balance).toFixed(2);

    const receiptBox = document.getElementById('topupReceiptBox');
    const qrWrap = document.getElementById('receiptQrWrap');
    receiptBox.style.display = 'block';
    document.getElementById('receiptTitle').innerText = `${method} top-up receipt`;

    if (method === 'Fawry') {
        document.getElementById('receiptCodeText').innerText = `Code: ${activeFawryCode}`;
        qrWrap.style.display = 'inline-block';
        document.getElementById('receiptQrImg').src =
            `https://api.qrserver.com/v1/create-qr-code/?size=125x125&data=${encodeURIComponent(activeFawryCode)}`;
        activeFawryCode = generateFawryCode(amount);
        refreshFawryPreview();
    } else {
        document.getElementById('receiptCodeText').innerText = `Ref: ${method.toUpperCase()}-${Date.now().toString().slice(-6)}`;
        qrWrap.style.display = 'none';
    }

    document.getElementById('receiptSummary').innerText =
        `Added ${Number(amount).toFixed(2)} EGP. New balance: ${Number(data.newBalance).toFixed(2)} EGP`;

    toast(`${Number(amount).toFixed(2)} EGP added with ${method}. New balance: ${Number(data.newBalance).toFixed(2)} EGP`);
}

const isAdmin = () => currentUser && currentUser.role === 'Admin';

function allowedTabs() {
    if (isAdmin()) return ['overview', 'gate', 'tickets', 'stations', 'lines', 'users', 'reports'];
    const p = currentUser.permissions || {};
    return [
        p.canValidateTickets && 'gate',
        p.canViewTickets && 'tickets',
        p.canViewStations && 'stations',
        'reports'
    ].filter(Boolean);
}

function openConsole() {
    const tabs = allowedTabs();
    document.getElementById('sUserName').innerText = currentUser.fullName;
    document.getElementById('consoleBadge').innerText = isAdmin() ? 'Admin console' : 'Staff console';
    document.getElementById('consoleIcon').innerText = isAdmin() ? 'A' : 'S';
    document.querySelectorAll('#consoleNav .nav-btn').forEach(b => b.style.display = tabs.includes(b.dataset.tab) ? '' : 'none');
    document.querySelectorAll('#screen-staff .admin-only').forEach(el => el.style.display = isAdmin() ? '' : 'none');
    showScreen('screen-staff');
    showConsoleTab(tabs[0] || 'none');
    toast(`Welcome, ${currentUser.fullName}.`);
}

function showConsoleTab(tab) {
    document.querySelectorAll('.console-tab').forEach(el => el.classList.toggle('active', el.id === 'c-' + tab));
    document.querySelectorAll('#consoleNav .nav-btn').forEach(b => b.classList.toggle('active', b.dataset.tab === tab));
    const loaders = { overview: loadStats, tickets: loadTickets, stations: loadStations, lines: loadLines, users: loadUsers, reports: loadReports };
    if (loaders[tab]) loaders[tab]();
}

async function loadStats() {
    const stats = await api('Metro/staff/stats');
    if (!stats) return;
    document.getElementById('statTickets').innerText = stats.totalTickets;
    document.getElementById('statRevenue').innerText = Number(stats.totalRevenue).toFixed(2);
    document.getElementById('statStations').innerText = stats.activeStations;
    document.getElementById('statUsers').innerText = stats.totalUsers;
}

async function loadTickets() {
    const data = await api('Metro/tickets');
    if (!data) return;
    allTickets = data;
    renderTickets();
}

function renderTickets() {
    const term = document.getElementById('ticketSearchInput').value.trim().toLowerCase();
    const list = allTickets.filter(t => `${t.ticketCode} ${t.passenger} ${t.email || ''}`.toLowerCase().includes(term));
    document.getElementById('ticketCount').innerText = list.length;
    document.getElementById('allTicketsList').innerHTML = list.map(t => `
        <div class="station-item">
            <div class="row-main">
                <strong>${esc(t.from)} to ${esc(t.to)}</strong>
                <div class="muted-text" style="font-size:0.8rem;">
                    ${esc(t.passenger)}${t.email ? ` (${esc(t.email)})` : ''}, ${esc(t.tripType)}, ${esc(t.date)}${t.fare !== null ? `, ${t.fare} EGP` : ''}
                </div>
                <div style="font-family:monospace; color:#FFC25C; font-size:0.85rem;">${esc(t.ticketCode)} (${t.remainingUses} uses left)</div>
            </div>
            <span class="${t.status === 'Active' ? 'badge-active' : 'badge-used'}">${t.status}</span>
        </div>
    `).join('') || '<p class="muted-text">No tickets found.</p>';
}

async function validateGateTicket() {
    const code = document.getElementById('gateCodeInput').value.trim();
    const resBox = document.getElementById('gateResultBox');
    if (!code) return toast('Enter a ticket code to validate.', true);

    try {
        const res = await fetch(`${API_BASE}/api/Metro/validate-ticket`, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ ticketCode: code })
        });
        if (res.status === 401) {
            logout();
            return toast('Your session ended. Please sign in again.', true);
        }
        const data = await parseResponse(res);
        resBox.style.display = 'block';
        resBox.style.borderColor = data.valid ? '#F5A524' : '#f87171';
        resBox.innerText = data.message || 'You do not have permission for this action.';
        if (data.valid) showTicketHolder(resBox, data);
    } catch {
        toast('We could not reach the server.', true);
    }
}

async function loadStations() {
    const [stations, lines] = await Promise.all([api('Metro/stations?includeInactive=true'), api('Metro/lines'), loadStationPhotos()]);
    if (!stations || !lines) return;
    staffStations = stations;
    metroLines = lines;
    filterStaffStations(document.getElementById('staffSearchInput').value);
}

function filterStaffStations(q) {
    const term = q.trim().toLowerCase();
    renderStaffStations(staffStations.filter(s => `${s.stationName} line ${s.lineNumber}`.toLowerCase().includes(term)));
}

function renderStaffStations(list) {
    document.getElementById('staffStCount').innerText = list.length;
    document.getElementById('staffStationsContainer').innerHTML = list.map(s => {
        const lineClosed = metroLines.some(l => l.lineNumber === s.lineNumber && !l.isActive);
        const status = lineClosed ? 'Line closed' : s.isActive ? 'Active' : 'Under maintenance';
        return `
        <div class="station-item">
            <div class="row-main">
                ${stationThumb(s.stationId)}<strong>${esc(s.stationName)}</strong>
                <span class="muted-text" style="font-size:0.78rem; margin-left:6px;">Line ${s.lineNumber}</span>
            </div>
            <div class="row-actions">
                <span class="${status === 'Active' ? 'badge-active' : 'badge-used'}">${status}</span>
                ${isAdmin() ? `
                    <button class="btn-sm" onclick="toggleStation(${s.stationId})">${s.isActive ? 'Disable' : 'Enable'}</button>
                    <button class="btn-sm" onclick="openStationForm(${s.stationId})">Edit</button>
                    <button class="btn-sm" onclick="pickStationPhoto(${s.stationId})">Photo</button>
                    <button class="btn-sm btn-danger" onclick="deleteStation(${s.stationId})">Delete</button>` : ''}
            </div>
        </div>`;
    }).join('') || '<p class="muted-text">No stations found.</p>';
}

async function toggleStation(id) {
    if (await api(`Admin/stations/${id}/toggle`, 'PUT')) {
        await loadStations();
        toast('Station status updated.');
    }
}

function openStationForm(id) {
    const s = staffStations.find(x => x.stationId === id);
    const lineOptions = metroLines.map(l => [l.lineNumber, `Line ${l.lineNumber}: ${l.name}`]);
    openForm(s ? 'Edit station' : 'Add station', [
        { name: 'stationName', label: 'Station name', value: s ? s.stationName : '' },
        { name: 'lineNumber', label: 'Metro line', value: s ? s.lineNumber : lineOptions[0]?.[0], options: lineOptions },
        { name: 'interchangeLine', label: 'Interchange with', value: s ? s.interchangeLine : 0, options: [[0, 'None'], ...lineOptions] }
    ], async v => {
        const body = { stationName: v.stationName, lineNumber: Number(v.lineNumber), interchangeLine: Number(v.interchangeLine) };
        const ok = await api(s ? `Admin/stations/${id}` : 'Admin/stations', s ? 'PUT' : 'POST', body);
        if (ok) await loadStations();
        return ok;
    });
}

async function deleteStation(id) {
    const s = staffStations.find(x => x.stationId === id);
    if (!confirm(`Delete station "${s.stationName}"?`)) return;
    if (await api(`Admin/stations/${id}`, 'DELETE')) {
        await loadStations();
        toast('Station deleted.');
    }
}

async function loadLines() {
    const lines = await api('Metro/lines');
    if (!lines) return;
    metroLines = lines;
    document.getElementById('linesList').innerHTML = lines.map(l => `
        <div class="station-item">
            <div class="row-main"><strong>Line ${l.lineNumber}</strong> <span class="muted-text">${esc(l.name)}</span></div>
            <div class="row-actions">
                <span class="${l.isActive ? 'badge-active' : 'badge-used'}">${l.isActive ? 'In service' : 'Closed'}</span>
                <button class="btn-sm" onclick="toggleLine(${l.lineNumber})">${l.isActive ? 'Close' : 'Open'}</button>
                <button class="btn-sm" onclick="openLineForm(${l.lineNumber})">Edit</button>
                <button class="btn-sm btn-danger" onclick="deleteLine(${l.lineNumber})">Delete</button>
            </div>
        </div>
    `).join('');
}

function openLineForm(number) {
    const line = metroLines.find(l => l.lineNumber === number);
    const fields = [{ name: 'name', label: 'Line name (from - to)', value: line ? line.name : '' }];
    if (!line) fields.unshift({ name: 'lineNumber', label: 'Line number', type: 'number', value: '' });
    openForm(line ? `Edit line ${number}` : 'Add metro line', fields, async v => {
        const body = { lineNumber: line ? number : Number(v.lineNumber), name: v.name };
        const ok = await api(line ? `Admin/lines/${number}` : 'Admin/lines', line ? 'PUT' : 'POST', body);
        if (ok) await loadLines();
        return ok;
    });
}

async function toggleLine(number) {
    if (await api(`Admin/lines/${number}/toggle`, 'PUT')) {
        await loadLines();
        toast('Line status updated.');
    }
}

async function deleteLine(number) {
    if (!confirm(`Delete line ${number}?`)) return;
    if (await api(`Admin/lines/${number}`, 'DELETE')) {
        await loadLines();
        toast('Line deleted.');
    }
}

async function loadUsers() {
    const data = await api('Admin/users');
    if (!data) return;
    userPhotos = Object.fromEntries((await api('Features/photos') || []).map(p => [p.userId, p.data]));
    allUsers = data;
    renderUsers();
}

function renderUsers() {
    const term = document.getElementById('userSearchInput').value.trim().toLowerCase();
    const list = allUsers.filter(u => `${u.name} ${u.email}`.toLowerCase().includes(term));
    const perm = (u, key, label) => `
        <label class="perm"><input type="checkbox" ${u[key] ? 'checked' : ''} onchange="setPermission(${u.userId}, '${key}', this.checked)">${label}</label>`;

    document.getElementById('usersList').innerHTML = list.map(u => `
        <div class="station-item">
            <div class="row-main">
                ${userThumb(u.userId)}<strong>${esc(u.name)}</strong>
                <span class="muted-text" style="font-size:0.78rem; margin-left:6px;">${esc(u.role)}</span>
                <div class="muted-text" style="font-size:0.8rem;">${esc(u.email)}</div>
                ${u.role === 'Staff' ? `<div class="row-actions" style="justify-content:flex-start; margin-top:6px;">
                    ${perm(u, 'canValidateTickets', 'Validate tickets')}
                    ${perm(u, 'canViewTickets', 'View tickets')}
                    ${perm(u, 'canViewStations', 'View stations')}
                </div>` : ''}
            </div>
            ${u.role === 'Admin' ? '<span class="badge-active">Administrator</span>' : `
            <div class="row-actions">
                <span class="${u.isDisabled ? 'badge-used' : 'badge-active'}">${u.isDisabled ? 'Disabled' : 'Active'}</span>
                <button class="btn-sm" onclick="toggleUser(${u.userId})">${u.isDisabled ? 'Enable' : 'Disable'}</button>
                <button class="btn-sm" onclick="openUserForm(${u.userId})">Edit</button>
                <button class="btn-sm btn-danger" onclick="deleteUser(${u.userId})">Delete</button>
            </div>`}
        </div>
    `).join('') || '<p class="muted-text">No users found.</p>';
}

async function setPermission(id, key, value) {
    const u = allUsers.find(x => x.userId === id);
    const body = {
        canValidateTickets: u.canValidateTickets,
        canViewTickets: u.canViewTickets,
        canViewStations: u.canViewStations,
        [key]: value
    };
    if (await api(`Admin/users/${id}/permissions`, 'PUT', body)) toast('Permissions updated.');
    await loadUsers();
}

function openUserForm(id) {
    const u = allUsers.find(x => x.userId === id);
    openForm(u ? 'Edit account' : 'Create staff account', [
        { name: 'name', label: 'Full name', value: u ? u.name : '' },
        { name: 'email', label: 'Email', type: 'email', value: u ? u.email : '' },
        { name: 'password', label: u ? 'New password (leave empty to keep)' : 'Password (6+ characters)', type: 'password', value: '', optional: !!u }
    ], async v => {
        const ok = await api(u ? `Admin/users/${id}` : 'Admin/staff', u ? 'PUT' : 'POST', v);
        if (ok) await loadUsers();
        return ok;
    });
}

async function toggleUser(id) {
    if (await api(`Admin/users/${id}/toggle`, 'PUT')) {
        await loadUsers();
        toast('Account status updated.');
    }
}

async function deleteUser(id) {
    const u = allUsers.find(x => x.userId === id);
    if (!confirm(`Delete the account of "${u.name}"?`)) return;
    if (await api(`Admin/users/${id}`, 'DELETE')) {
        await loadUsers();
        toast('Account deleted.');
    }
}

function openForm(title, fields, onSave) {
    document.getElementById('formTitle').innerText = title;
    document.getElementById('formFields').innerHTML = fields.map(f => `
        <div class="dark-input-group">
            <label>${esc(f.label)}</label>
            ${f.options
            ? `<select name="${f.name}">${f.options.map(([v, text]) => `<option value="${v}" ${v === f.value ? 'selected' : ''}>${esc(text)}</option>`).join('')}</select>`
            : `<input name="${f.name}" type="${f.type || 'text'}" value="${esc(f.value)}" autocomplete="${f.type === 'password' ? 'new-password' : 'off'}" ${f.optional ? '' : 'required'}>`}
        </div>
    `).join('');
    formHandler = onSave;
    document.getElementById('formModal').classList.add('open');
}

function closeForm() {
    formHandler = null;
    document.getElementById('formModal').classList.remove('open');
}

async function submitForm(e) {
    e.preventDefault();
    const values = Object.fromEntries(new FormData(e.target));
    if (formHandler && await formHandler(values)) {
        closeForm();
        toast('Saved.');
    }
}

function formatBilingualMessage(rawText) {
    const lines = String(rawText || '')
        .split(/\r?\n/)
        .map(l => l.trim())
        .filter(Boolean);

    const arLines = [];
    const enLines = [];

    for (const line of lines) {
        const arCount = (line.match(/[\u0600-\u06FF]/g) || []).length;
        const enCount = (line.match(/[A-Za-z]/g) || []).length;
        if (arCount >= enCount) arLines.push(line);
        else enLines.push(line);
    }

    return [...arLines, ...enLines].map(line => {
        const arCount = (line.match(/[\u0600-\u06FF]/g) || []).length;
        const enCount = (line.match(/[A-Za-z]/g) || []).length;
        const isAr = arCount >= enCount;
        const safe = line
            .replace(/&/g, '&amp;')
            .replace(/</g, '&lt;')
            .replace(/>/g, '&gt;');
        return `<div dir="${isAr ? 'rtl' : 'ltr'}" style="direction:${isAr ? 'rtl' : 'ltr'}; text-align:${isAr ? 'right' : 'left'}; margin-bottom:6px;">${safe}</div>`;
    }).join('');
}

function toggleChat() {
    const p = document.getElementById('chatPopup');
    p.style.display = p.style.display === 'flex' ? 'none' : 'flex';
}

async function sendChat() {
    const inp = document.getElementById('chatInput');
    const msg = inp.value.trim();
    if (!msg) return;
    const box = document.getElementById('chatMsgs');

    const isUserAr = (msg.match(/[\u0600-\u06FF]/g) || []).length >= (msg.match(/[A-Za-z]/g) || []).length;
    box.innerHTML += `<div class="m-usr" dir="${isUserAr ? 'rtl' : 'ltr'}" style="direction:${isUserAr ? 'rtl' : 'ltr'}; text-align:${isUserAr ? 'right' : 'left'};">${msg.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;')}</div>`;
    inp.value = '';
    box.scrollTop = box.scrollHeight;

    const res = await fetch(`${API_BASE}/api/Chatbot/ask`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ message: msg })
    });
    const data = await parseResponse(res);
    const replyText = data.reply || data.message || '';
    const isBotAr = (replyText.match(/[\u0600-\u06FF]/g) || []).length >= (replyText.match(/[A-Za-z]/g) || []).length;

    box.innerHTML += `<div class="m-bot" dir="${isBotAr ? 'rtl' : 'ltr'}" style="direction:${isBotAr ? 'rtl' : 'ltr'}; text-align:${isBotAr ? 'right' : 'left'};">${formatBilingualMessage(replyText)}</div>`;
    box.scrollTop = box.scrollHeight;
}

function toggleUserMenu(e) {
    if (e) e.stopPropagation();
    const m = document.getElementById('userMenu');
    if (m) m.classList.toggle('open');
}

function togglePass(id) {
    const input = document.getElementById(id);
    if (!input) return;
    const btn = input.parentElement.querySelector('.eye-btn');
    const show = input.type === 'password';
    input.type = show ? 'text' : 'password';
    btn.classList.toggle('shown', show);
}

document.addEventListener('click', () => {
    const m = document.getElementById('userMenu');
    if (m) m.classList.remove('open');
});

const QUESTIONS = [
    'What was the name of your first school?',
    'What is your childhood nickname?',
    'What was the name of your first pet?',
    'In which city was your mother born?'
];
let stationPhotos = {};
let userPhotos = {};
let scanStream = null;
let xSubmit = null;

const byId = id => document.getElementById(id);
const questionOptions = selected => QUESTIONS.map(q => `<option value="${q}" ${q === selected ? 'selected' : ''}>${q}</option>`).join('');
const field = (id, label, type = 'text', value = '') =>
    `<div class="dark-input-group"><label for="${id}">${label}</label><input id="${id}" type="${type}" value="${esc(value)}" autocomplete="${type === 'password' ? 'new-password' : 'off'}"></div>`;

byId('regQuestion').innerHTML = questionOptions();

function openX(title, html) {
    byId('xTitle').innerText = title;
    byId('xBody').innerHTML = html;
    byId('xModal').classList.add('open');
}
function closeX() { byId('xModal').classList.remove('open'); }

function openForgot() {
    openX('Reset password', `${field('fgEmail', 'Email', 'email', byId('loginEmail').value)}
        <button class="btn-blue" onclick="forgotNext()">Continue</button>`);
}

async function forgotNext() {
    const email = byId('fgEmail').value.trim();
    if (!email) return toast('Enter your email.', true);
    const data = await api('Features/forgot/question', 'POST', { email });
    if (!data) return;
    xSubmit = email;
    openX('Reset password', `<p class="muted-text" style="margin-bottom:12px;">${esc(data.question)}</p>
        ${field('fgAnswer', 'Your answer')}${field('fgPass', 'New password (6+ characters)', 'password')}${field('fgPass2', 'Repeat new password', 'password')}
        <button class="btn-blue" onclick="forgotSave()">Save new password</button>`);
}

async function forgotSave() {
    if (byId('fgPass').value !== byId('fgPass2').value) return toast('The two passwords do not match.', true);
    const ok = await api('Features/forgot/reset', 'POST', { email: xSubmit, answer: byId('fgAnswer').value, newPassword: byId('fgPass').value });
    if (ok) { closeX(); toast('Password changed. You can sign in now.'); }
}

async function openAccount() {
    byId('userMenu').classList.remove('open');
    const me = await api('Features/me');
    if (!me) return;
    openX('My account', `
        <p class="muted-text" style="margin-bottom:12px;">${esc(me.email)}</p>
        <div class="photo-row"><span id="accPhoto" class="thumb big"></span>
            <button type="button" class="btn-sm" onclick="pickAvatar()">Change photo</button>
            <button type="button" class="btn-sm" onclick="removeAvatar()">Remove photo</button></div>
        ${field('accName', 'Full name', 'text', me.name)}${field('accPhone', 'Mobile number', 'tel', me.phone)}
        <button class="btn-blue" onclick="saveProfile()">Save details</button>
        <hr class="x-sep">
        ${field('accCurrent', 'Current password', 'password')}
        ${field('accNew', 'New password (leave empty to keep)', 'password')}
        <div class="dark-input-group"><label for="accQuestion">Security question</label><select id="accQuestion">${questionOptions(me.question)}</select></div>
        ${field('accAnswer', me.question ? 'Answer (leave empty to keep)' : 'Your answer')}
        <button class="btn-blue" onclick="saveSecurity()">Save password and question</button>`);
    renderAvatar();
}

async function saveProfile() {
    const data = await api('Features/me', 'PUT', { name: byId('accName').value, phone: byId('accPhone').value });
    if (!data) return;
    currentUser.fullName = data.name;
    byId('pUserName').innerText = data.name.split(' ')[0];
    byId('sUserName').innerText = data.name;
    renderAvatar();
    toast('Saved.');
}

async function saveSecurity() {
    const ok = await api('Features/me/security', 'PUT', {
        currentPassword: byId('accCurrent').value, newPassword: byId('accNew').value,
        question: byId('accQuestion').value, answer: byId('accAnswer').value
    });
    if (ok) { closeX(); toast('Saved.'); }
}

const thumb = src => src ? `<img class="thumb" src="${esc(src)}" alt="">` : '';
const userThumb = id => thumb(userPhotos[id]);
const stationThumb = id => thumb(stationPhotos[id]);

function resizeImage(file, width, height) {
    return new Promise((resolve, reject) => {
        const url = URL.createObjectURL(file);
        const img = new Image();
        img.onload = () => {
            const canvas = document.createElement('canvas');
            canvas.width = width;
            canvas.height = height;
            const scale = Math.max(width / img.width, height / img.height);
            canvas.getContext('2d').drawImage(img, (width - img.width * scale) / 2, (height - img.height * scale) / 2, img.width * scale, img.height * scale);
            URL.revokeObjectURL(url);
            resolve(canvas.toDataURL('image/jpeg', 0.82));
        };
        img.onerror = () => { URL.revokeObjectURL(url); reject(); };
        img.src = url;
    });
}

async function renderAvatar() {
    if (!currentUser) return;
    const data = await api(`Features/photo/${currentUser.userId}`);
    if (!data || !currentUser) return;
    const initial = esc((currentUser.fullName || 'U').trim().charAt(0).toUpperCase());
    [byId('pAvatar'), byId('accPhoto')].forEach(el => {
        if (el) el.innerHTML = data.data ? `<img src="${esc(data.data)}" alt="">` : initial;
    });
    byId('removeAvatarBtn').style.display = data.data ? 'block' : 'none';
}

async function onAvatarPicked(e) {
    const file = e.target.files[0];
    e.target.value = '';
    if (!file || !currentUser) return;
    let data;
    try { data = await resizeImage(file, 160, 160); }
    catch { return toast('Choose a valid image file.', true); }
    if (await api('Features/photo', 'PUT', { data })) { await renderAvatar(); toast('Your photo was updated.'); }
}

async function removeAvatar() {
    if (await api('Features/photo', 'PUT', { data: null })) await renderAvatar();
}

async function loadStationPhotos() {
    const list = await api('Features/station-photos');
    if (list) stationPhotos = Object.fromEntries(list.map(p => [p.stationId, p.data]));
}

function pickStationPhoto(id) {
    const input = byId('stationPhotoInput');
    input.value = '';
    input.onchange = async () => {
        if (!input.files[0]) return;
        let data;
        try { data = await resizeImage(input.files[0], 480, 270); }
        catch { return toast('Choose a valid image file.', true); }
        if (await api(`Features/station-photos/${id}`, 'PUT', { data })) { await loadStations(); toast('Saved.'); }
    };
    input.click();
}

function showRoutePhotos(startId, endId) {
    byId('routePhotos').innerHTML = [startId, endId].filter(id => stationPhotos[id]).map(id => {
        const s = allStations.find(x => x.stationId === id);
        return `<figure><img src="${esc(stationPhotos[id])}" alt=""><figcaption>${esc(s?.stationName)}</figcaption></figure>`;
    }).join('');
}

async function openReportForm() {
    if (!allStations.length) await fetchStations();
    openX('New report', `
        <div class="dark-input-group"><label for="rpCategory">Problem type</label><select id="rpCategory">
            ${['Ticket gate', 'Escalator or lift', 'Train delay', 'Cleanliness', 'Payment', 'Other'].map(c => `<option value="${c}">${c}</option>`).join('')}</select></div>
        <div class="dark-input-group"><label for="rpStation">Station</label><select id="rpStation"><option value="">Not specific</option>
            ${allStations.map(s => `<option value="${esc(s.stationName)}">${esc(s.stationName)}</option>`).join('')}</select></div>
        <div class="dark-input-group"><label for="rpDetails">Details</label><textarea id="rpDetails" rows="4" maxlength="1000"></textarea></div>
        <button class="btn-blue" onclick="sendReport()">Send report</button>`);
}

async function sendReport() {
    const ok = await api('Features/reports', 'POST', { category: byId('rpCategory').value, stationName: byId('rpStation').value, details: byId('rpDetails').value });
    if (!ok) return;
    closeX();
    toast('Your report was sent.');
    loadReports();
}

function openPassengerReports() {
    showPassengerView('reports');
    loadReports();
}

async function loadReports() {
    const list = await api('Features/reports');
    if (!list || !currentUser) return;
    const admin = isAdmin();
    byId(currentUser.role === 'Passenger' ? 'myReportsList' : 'reportsList').innerHTML = list.map(r => `
        <div class="station-item">
            <div class="row-main"><strong>${esc(r.category)}</strong> <span class="muted-text">${esc(r.station)}</span>
                <div class="muted-text">${admin ? `${esc(r.by)} (${esc(r.role)}), ` : ''}${esc(r.date)}</div>
                <div dir="auto">${esc(r.details)}</div>
                ${r.reply ? `<div class="report-reply" dir="auto">${esc(r.reply)}</div>` : ''}
            </div>
            <div class="row-actions"><span class="${r.status === 'Resolved' ? 'badge-used' : 'badge-active'}">${esc(r.status)}</span>
                ${admin ? `<button class="btn-sm" onclick="editReport(${r.id})">Update</button>` : ''}</div>
        </div>`).join('') || '<p class="muted-text">No reports yet.</p>';
}

async function editReport(id) {
    const r = (await api('Features/reports'))?.find(x => x.id === id);
    if (!r) return;
    openForm('Update report', [
        { name: 'status', label: 'Status', value: r.status, options: ['Open', 'In progress', 'Resolved'].map(s => [s, s]) },
        { name: 'reply', label: 'Reply', value: r.reply, optional: true }
    ], async v => {
        const ok = await api(`Features/reports/${id}`, 'PUT', v);
        if (ok) await loadReports();
        return ok;
    });
}
async function loadCharts() {
    const data = await api('Features/charts');
    if (!data) return;
    const columns = (id, key) => {
        const max = Math.max(1, ...data.days.map(d => d[key]));
        byId(id).innerHTML = data.days.map(d => `
            <div class="col" title="${d.day}: ${d[key]}"><b>${d[key] || ''}</b>
                <i style="height:${(d[key] / max) * 120}px"></i><span>${d.day.slice(3)}</span></div>`).join('');
    };
    columns('chartTickets', 'tickets');
    columns('chartRevenue', 'revenue');
    const top = Math.max(1, ...data.top.map(t => t.count));
    byId('chartStations').innerHTML = data.top.map(t => `
        <div class="h-bar"><div><span>${esc(t.station)}</span><b>${t.count}</b></div><i style="width:${(t.count / top) * 100}%"></i></div>`).join('')
        || '<p class="muted-text">No tickets yet.</p>';
}
function readQr(source, width, height) {
    const canvas = document.createElement('canvas');
    canvas.width = width;
    canvas.height = height;
    const ctx = canvas.getContext('2d', { willReadFrequently: true });
    ctx.fillStyle = '#fff';
    ctx.fillRect(0, 0, width, height);
    ctx.drawImage(source, 0, 0, width, height);
    return jsQR(ctx.getImageData(0, 0, width, height).data, width, height)?.data;
}

function useCode(code) {
    byId('gateCodeInput').value = code;
    byId('gateResultBox').style.display = 'none';
    toast('Code read. Press Validate ticket.');
}

async function startScan() {
    if (typeof jsQR !== 'function' || !navigator.mediaDevices?.getUserMedia)
        return toast('Camera scanning is not available here.', true);
    stopScan();
    try { scanStream = await navigator.mediaDevices.getUserMedia({ video: { facingMode: 'environment' } }); }
    catch { return toast('We could not open the camera.', true); }
    const video = byId('scanVideo');
    video.srcObject = scanStream;
    byId('scanBox').style.display = 'block';
    await video.play();
    const tick = () => {
        if (!scanStream) return;
        const code = video.videoWidth && readQr(video, video.videoWidth, video.videoHeight);
        if (code) { stopScan(); return useCode(code); }
        requestAnimationFrame(tick);
    };
    tick();
}

function stopScan() {
    scanStream?.getTracks().forEach(t => t.stop());
    scanStream = null;
    byId('scanBox').style.display = 'none';
}

function scanImage(e) {
    const file = e.target.files[0];
    e.target.value = '';
    if (!file || typeof jsQR !== 'function') return;
    const url = URL.createObjectURL(file);
    const img = new Image();
    img.onload = () => {
        const pad = document.createElement('canvas');
        const size = Math.min(1000, Math.max(300, img.width));
        pad.width = pad.height = size + 80;
        const ctx = pad.getContext('2d');
        ctx.fillStyle = '#fff';
        ctx.fillRect(0, 0, pad.width, pad.height);
        ctx.drawImage(img, 40, 40, size, size * img.height / img.width);
        const code = readQr(pad, pad.width, pad.height);
        URL.revokeObjectURL(url);
        code ? useCode(code) : toast('No QR code found in this image.', true);
    };
    img.onerror = () => toast('Choose a valid image file.', true);
    img.src = url;
}

async function showTicketHolder(box, data) {
    const photo = await api(`Features/photo/${data.userId}`);
    box.insertAdjacentHTML('beforeend', `<div class="photo-row">${thumb(photo?.data)}<strong>${esc(data.passenger)}</strong></div>`);
}

const baseShowTab = showConsoleTab;
showConsoleTab = function (tab) {
    stopScan();
    baseShowTab(tab);
    if (tab === 'overview') loadCharts();
};

const baseEnter = enterPortal;
enterPortal = async function () {
    closeX();
    document.querySelectorAll('.staff-only').forEach(el => el.style.display = currentUser.role === 'Staff' ? '' : 'none');
    if (currentUser.role === 'Passenger') await loadStationPhotos();
    await baseEnter();
};

const baseLogout = logout;
logout = function () {
    stopScan();
    closeX();
    byId('xBody').innerHTML = '';
    ['reportsList', 'myReportsList', 'routePhotos', 'pAvatar'].forEach(id => byId(id).innerHTML = '');
    userPhotos = {};
    baseLogout();
};

const AR = {};
`Welcome Back!=أهلاً بعودتك
Access your Cairo Smart Metro account and continue your journey.=ادخل على حسابك في مترو القاهرة الذكي وكمّل رحلتك.
Passenger=راكب
Staff=موظف
Admin=مدير
Email Address=البريد الإلكتروني
Email=البريد الإلكتروني
Password=كلمة السر
Enter your password=اكتب كلمة السر
Sign In=تسجيل الدخول
Don't have an account?=معندكش حساب؟
Create Account=إنشاء حساب
Create Admin=إنشاء مدير
First time?=أول مرة؟
Create the admin account=إنشاء حساب المدير
Forgot password?=نسيت كلمة السر؟
Your Journey=رحلتك
Starts Here=تبدأ من هنا
A smarter way to travel across Cairo. Book your tickets, manage your metro passes, and access all your travel services in one place.=طريقة أذكى للتنقل في القاهرة. احجز تذاكرك وتابع اشتراكاتك وكل خدمات السفر في مكان واحد.
Start Your=ابدأ
Journey=الرحلة
Create a passenger account to book tickets, manage your metro passes, and access all your travel services in one place.=اعمل حساب راكب علشان تحجز تذاكر وتتابع اشتراكاتك في مكان واحد.
Join Cairo Smart Metro and start travelling smarter.=انضم لمترو القاهرة الذكي.
This is the first administrator account of the system.=ده أول حساب مدير في النظام.
Full Name=الاسم بالكامل
Full name=الاسم بالكامل
Enter your full name=اكتب اسمك بالكامل
Choose a password=اختار كلمة سر
Already registered?=عندك حساب؟
Security question (to recover your password)=سؤال الأمان (لاسترجاع كلمة السر)
Security question=سؤال الأمان
Your answer=إجابتك
What was the name of your first school?=ما اسم أول مدرسة ليك؟
What is your childhood nickname?=ما اسم دلعك وانت صغير؟
What was the name of your first pet?=ما اسم أول حيوان أليف عندك؟
In which city was your mother born?=والدتك اتولدت في أنهي مدينة؟
Cairo Smart Metro=مترو القاهرة الذكي
Cairo Smart Metro Operations=تشغيل مترو القاهرة الذكي
Dashboard=الرئيسية
Book a Trip=حجز رحلة
My Bookings=حجوزاتي
Metro Passes=الاشتراكات
Metro passes=الاشتراكات
Wallet=المحفظة
Report a problem=إبلاغ عن مشكلة
Balance:=الرصيد:
EGP=جنيه
Welcome,=أهلاً،
My account=حسابي
Change photo=تغيير الصورة
Remove photo=حذف الصورة
Logout=تسجيل الخروج
Smarter Journeys.=رحلات أذكى.
Simpler Travel.=وتنقل أسهل.
Experience a better way to navigate Cairo with Cairo Smart Metro. Plan your trips, book digital tickets, manage your metro passes, and enjoy seamless travel across all three metro lines.=خطط رحلتك واحجز تذاكر رقمية وتابع اشتراكك واتنقل بسهولة على خطوط المترو الثلاثة.
Plan Your Journey=خطط رحلتك
View My Tickets=تذاكري
Metro Lines=خطوط المترو
Stations=المحطات
Digital Tickets=تذاكر رقمية
Fares and zones=الأسعار والمناطق
Your fare depends on the number of stations you travel. Round-trip tickets cover the journey out and back.=السعر حسب عدد المحطات. تذكرة الذهاب والعودة تغطي الرحلتين.
Zone 1=المنطقة 1
Zone 2=المنطقة 2
Zone 3=المنطقة 3
1 to 9 stations=من 1 إلى 9 محطات
10 to 16 stations=من 10 إلى 16 محطة
17 or more stations=17 محطة أو أكتر
Round trip: 20.00 EGP=ذهاب وعودة: 20 جنيه
Round trip: 30.00 EGP=ذهاب وعودة: 30 جنيه
Round trip: 40.00 EGP=ذهاب وعودة: 40 جنيه
Network map=خريطة الشبكة
Select the map to enlarge it and see every station and interchange.=اضغط على الخريطة لتكبيرها.
Line 1: Helwan to New El-Marg=الخط 1: حلوان - المرج الجديدة
Line 2: Shubra El-Kheima to El-Mounib=الخط 2: شبرا الخيمة - المنيب
Line 3: Adly Mansour to Rod El Farag / Cairo University=الخط 3: عدلي منصور - روض الفرج / جامعة القاهرة
View full screen=عرض بملء الشاشة
Enlarge=تكبير
Route & ticket=المسار والتذكرة
Payment=الدفع
E-ticket=التذكرة
Plan your journey=خطط رحلتك
Check the lines and interchange stations before you choose your route=راجع الخطوط ومحطات التبادل قبل اختيار المسار
One-Way=ذهاب
One journey at the standard fare=رحلة واحدة بالسعر العادي
Round-Trip=ذهاب وعودة
Outbound and return at twice the fare=رحلتين بضعف السعر
Departure station=محطة القيام
Destination station=محطة الوصول
Search by station name or line=ابحث باسم المحطة أو الخط
Continue to payment=متابعة للدفع
Choose how to pay=اختار طريقة الدفع
Metro wallet=محفظة المترو
Visa Card=بطاقة فيزا
Visa card=بطاقة فيزا
Debit or credit card=بطاقة بنكية
Metro pass=اشتراك المترو
Use your active pass=استخدم اشتراكك
No active pass=لا يوجد اشتراك
Card number=رقم البطاقة
Expiry date=تاريخ الانتهاء
Route=المسار
Interchange=التبديل
Ticket type=نوع التذكرة
Total fare=الإجمالي
Back=رجوع
Confirm and pay=تأكيد ودفع
Ticket issued=تم إصدار التذكرة
Hold this QR code against the reader at the entry gate.=قرّب كود QR من قارئ البوابة.
View my tickets=عرض تذاكري
My tickets and trip history=تذاكري ورحلاتي
Show the QR code of an active ticket at the station entry gate.=اعرض كود التذكرة السارية على بوابة المحطة.
Pay once from your wallet and travel without buying a ticket for every journey.=ادفع مرة من المحفظة وسافر من غير تذكرة لكل رحلة.
Student pass=اشتراك الطلبة
50% student discount=خصم 50% للطلبة
60 trips, valid for 90 days=60 رحلة لمدة 90 يوم
Get student pass=اشترك للطلبة
Monthly commuter=الاشتراك الشهري
For daily travel=للتنقل اليومي
60 trips, valid for 30 days=60 رحلة لمدة 30 يوم
Get monthly pass=اشترك شهري
Quarterly pass=اشتراك 3 شهور
Best value for regular riders=الأوفر للركاب الدائمين
180 trips, valid for 90 days=180 رحلة لمدة 90 يوم
Get quarterly pass=اشترك 3 شهور
Top up your wallet=اشحن محفظتك
Outlet, app or e-wallet=منفذ أو تطبيق أو محفظة
InstaPay=إنستاباي
Instant bank transfer=تحويل بنكي فوري
Amount (EGP)=المبلغ (جنيه)
Fawry mobile number (optional)=رقم موبايل فوري (اختياري)
Fawry payment code=كود دفع فوري
InstaPay address or mobile number=عنوان إنستاباي أو رقم الموبايل
Add funds=إضافة الرصيد
Top-up confirmed=تم الشحن
Operations=التشغيل
Overview=نظرة عامة
Gate=البوابة
Tickets=التذاكر
Metro lines=خطوط المترو
Users & staff=المستخدمين والموظفين
Users and staff=المستخدمين والموظفين
Reports=البلاغات
Staff console=لوحة الموظف
Admin console=لوحة المدير
Tickets issued=التذاكر المصدرة
Revenue (EGP)=الإيرادات (جنيه)
Active stations=المحطات العاملة
Registered passengers=الركاب المسجلين
Revenue includes ticket fares and metro passes.=الإيرادات تشمل التذاكر والاشتراكات.
Tickets per day=التذاكر باليوم
Ticket revenue per day (EGP)=إيراد التذاكر باليوم (جنيه)
Most used stations=أكتر المحطات استخداماً
No tickets yet.=لا توجد تذاكر بعد.
Gate validation=فحص التذاكر
Enter a passenger's ticket code to check it and allow entry.=اكتب كود تذكرة الراكب للتحقق منها.
Ticket code=كود التذكرة
Validate ticket=تحقق من التذكرة
Scan with camera=مسح بالكاميرا
Read QR from image=قراءة QR من صورة
Stop camera=إيقاف الكاميرا
All tickets (=كل التذاكر (
Search by code or passenger=ابحث بالكود أو الراكب
Search stations=ابحث عن محطة
+ Add station=+ إضافة محطة
+ Add line=+ إضافة خط
+ Create staff account=+ حساب موظف جديد
Search by name or email=ابحث بالاسم أو الإيميل
Validate tickets=فحص التذاكر
View tickets=عرض التذاكر
View stations=عرض المحطات
Administrator=مدير النظام
Active=نشط
Used=مستخدمة
Disabled=موقوف
Disable=إيقاف
Enable=تفعيل
Edit=تعديل
Delete=حذف
Photo=صورة
Open=مفتوح
Close=إغلاق
Closed=مغلق
In service=يعمل
Line closed=الخط مغلق
Under maintenance=تحت الصيانة
Cancel=إلغاء
Save=حفظ
Saved.=تم الحفظ.
Reset password=استعادة كلمة السر
Continue=متابعة
New password (6+ characters)=كلمة السر الجديدة (6 حروف على الأقل)
Repeat new password=أعد كلمة السر الجديدة
Save new password=حفظ كلمة السر
Mobile number=رقم الموبايل
Save details=حفظ البيانات
Current password=كلمة السر الحالية
New password (leave empty to keep)=كلمة سر جديدة (سيبها فاضية لو مش هتغير)
Answer (leave empty to keep)=الإجابة (سيبها فاضية لو مش هتغير)
Save password and question=حفظ كلمة السر والسؤال
My reports=بلاغاتي
Fault reports=بلاغات الأعطال
+ New report=+ بلاغ جديد
New report=بلاغ جديد
Problem type=نوع المشكلة
Ticket gate=بوابة التذاكر
Escalator or lift=سلم متحرك أو أسانسير
Train delay=تأخير القطار
Cleanliness=النظافة
Other=أخرى
Station=المحطة
Not specific=غير محددة
Details=التفاصيل
Send report=إرسال البلاغ
Update report=تحديث البلاغ
Update=تحديث
Status=الحالة
Reply=الرد
In progress=جاري العمل
Resolved=تم الحل
No reports yet.=لا توجد بلاغات.
Your report was sent.=تم إرسال البلاغ.
Metro Assistant=مساعد المترو
Send=إرسال
Type your question=اكتب سؤالك
Invalid email or password.=الإيميل أو كلمة السر غير صحيحة.
Too many attempts. Try again after 15 minutes.=محاولات كتير غلط. حاول بعد 15 دقيقة.
The answer is not correct.=الإجابة غير صحيحة.
Password recovery is not available for this email. Contact the administrator.=الاستعادة غير متاحة للإيميل ده. تواصل مع المدير.
Password must be at least 6 characters.=كلمة السر لازم 6 حروف على الأقل.
The current password is not correct.=كلمة السر الحالية غير صحيحة.
The two passwords do not match.=كلمتا السر غير متطابقتين.
Password changed. You can sign in now.=تم تغيير كلمة السر. سجل دخولك.
Enter a valid Egyptian mobile number.=اكتب رقم موبايل مصري صحيح.
Code read. Press Validate ticket.=تمت قراءة الكود. اضغط تحقق من التذكرة.
We could not open the camera.=تعذر فتح الكاميرا.
No QR code found in this image.=مفيش كود QR في الصورة.`.split('\n').forEach(line => {
    const i = line.indexOf('=');
    AR[line.slice(0, i)] = line.slice(i + 1);
});

let lang = 'en';
try { lang = localStorage.getItem('metroLang') || 'en'; } catch { }
const originals = new WeakMap();

function translate(node, key, read, write) {
    let saved = originals.get(node);
    if (!saved) originals.set(node, saved = {});
    const now = read();
    if (!saved[key] || now !== saved[key].shown) saved[key] = { en: now };
    const en = saved[key].en;
    const ar = AR[en.trim().replace(/\s+/g, ' ')];
    saved[key].shown = lang === 'ar' && ar ? en.replace(en.trim(), ar) : en;
    if (saved[key].shown !== now) write(saved[key].shown);
}

function applyLang(root = document.body) {
    const walker = document.createTreeWalker(root, NodeFilter.SHOW_TEXT | NodeFilter.SHOW_ELEMENT);
    for (let n = root; n; n = walker.nextNode()) {
        if (n.nodeType === 3) {
            if (!n.parentElement.closest('script, #langBtn, .chat-msgs')) translate(n, 'text', () => n.nodeValue, v => n.nodeValue = v);
        } else if (n.placeholder) {
            translate(n, 'ph', () => n.placeholder, v => n.placeholder = v);
        }
    }
}

const observer = new MutationObserver(() => {
    observer.disconnect();
    applyLang();
    watch();
});
const watch = () => observer.observe(document.body, { childList: true, subtree: true, characterData: true });

function setLang(value) {
    lang = value;
    try { localStorage.setItem('metroLang', value); } catch { }
    observer.disconnect();
    document.documentElement.lang = value;
    document.documentElement.dir = value === 'ar' ? 'rtl' : 'ltr';
    document.getElementById('langBtn').innerText = value === 'ar' ? 'English' : 'العربية';
    applyLang();
    watch();
}
function toggleLang() { setLang(lang === 'ar' ? 'en' : 'ar'); }
setLang(lang);
