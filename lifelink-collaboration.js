/* LifeLink Collaboration Mode — authenticated, peer-to-peer shared workspace. */
(function (root) {
  'use strict';
  const VERSION = '1.0.0';
  const $ = (selector, scope) => (scope || document).querySelector(selector);
  const esc = value => String(value == null ? '' : value).replace(/[&<>"']/g, ch => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[ch]));
  const uid = () => (root.crypto && root.crypto.randomUUID ? root.crypto.randomUUID() : 'llc-' + Date.now().toString(36) + Math.random().toString(36).slice(2));
  const cleanEmail = value => String(value || '').trim().toLowerCase().slice(0, 254);
  const validEmail = value => /^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(value);
  const clone = value => JSON.parse(JSON.stringify(value));
  const MAX_PEERS = 8, MAX_MESSAGE = 180000, HEARTBEAT_MS = 30000;
  let rootEl = null, channel = null, room = null, user = null, host = false;
  let peers = new Map(), localStream = null, remoteStreams = new Map(), heartbeat = null, closed = true;
  let lastSent = '', pendingOffer = new Set(), uiBusy = false, workspaceEventsBound = false;

  function accountKey() {
    return 'lifelink.collaboration.v1.' + cleanEmail(typeof currentEmail !== 'undefined' ? currentEmail : 'local');
  }
  function getStoredRoom(code) {
    try {
      const all = JSON.parse(localStorage.getItem(accountKey()) || '{}');
      return all[code] && typeof all[code] === 'object' ? all[code] : null;
    } catch (_) { return null; }
  }
  function saveRoom() {
    if (!room || !code()) return;
    try {
      const all = JSON.parse(localStorage.getItem(accountKey()) || '{}');
      all[code()] = room;
      const keys = Object.keys(all);
      while (keys.length > 12) delete all[keys.shift()];
      localStorage.setItem(accountKey(), JSON.stringify(all));
    } catch (error) { notify('The shared workspace could not be saved on this device.'); }
    try {
      if (typeof S !== 'undefined' && S && S.loggedIn) {
        if (!S.collaboration || typeof S.collaboration !== 'object') S.collaboration = {};
        if (!S.collaboration.sharedWorkspaces || typeof S.collaboration.sharedWorkspaces !== 'object') S.collaboration.sharedWorkspaces = {};
        S.collaboration.sharedWorkspaces[code()] = clone(room);
        if (typeof save === 'function') save();
      }
    } catch (error) { console.warn('LifeLink collaboration account save failed', error); }
  }
  function code() { return room && room.code || ''; }
  function notify(message) {
    if (typeof root.toast === 'function') root.toast(message);
    else console.info('[LifeLink Collaboration] ' + message);
  }
  async function sessionUser() {
    if (typeof supabaseClient === 'undefined' || !supabaseClient) {
      if (typeof ensureSupabaseClient !== 'function' || !await ensureSupabaseClient())
        throw new Error('Sign in to LifeLink before starting a collaboration session.');
    }

    // Collaboration uses Supabase Realtime for presence and signalling. Read
    // the persisted auth session first, then explicitly provide its JWT to
    // Realtime before creating/subscribing to any collaboration channel.
    const result = await supabaseClient.auth.getSession();
    if (result.error) throw result.error;
    const session = result.data && result.data.session;
    if (!session || !session.access_token || !session.user)
      throw new Error('Your LifeLink sign-in session is missing or expired. Sign out and sign back in before using Collaboration Mode.');

    if (supabaseClient.realtime && typeof supabaseClient.realtime.setAuth === 'function') {
      await supabaseClient.realtime.setAuth(session.access_token);
    }
    return session.user;
  }
  function makeWorkspace() {
    const now = Date.now();
    const tasks = Array.isArray(S && S.tasks) ? S.tasks.slice(0, 100).map(item => ({
      id: String(item.id || uid()), title: String(item.title || 'Untitled task').slice(0, 180),
      done: !!(item.done || item.completed), priority: ['High','Medium','Low'].includes(item.priority) ? item.priority : 'Medium',
      due: String(item.due || item.date || '').slice(0, 20), updatedAt: Number(item.updatedAt || item.createdAt || now)
    })) : [];
    const events = Array.isArray(S && S.events) ? S.events.slice(0, 100).map(item => ({
      id: String(item.id || uid()), title: String(item.title || 'Untitled event').slice(0, 180),
      date: String(item.date || '').slice(0, 20), time: String(item.time || '').slice(0, 10),
      location: String(item.location || '').slice(0, 180), updatedAt: Number(item.updatedAt || item.createdAt || now)
    })) : [];
    const notes = Array.isArray(S && S.notes) ? S.notes.slice(0, 20).map(item => ({
      id: String(item.id || uid()), title: String(item.title || 'Untitled note').slice(0, 180),
      body: String(item.body || item.text || '').slice(0, 2500), updatedAt: Number(item.updatedAt || item.createdAt || now)
    })) : [];
    return { tasks, events, notes, updatedAt: now };
  }
  function mergeList(left, right) {
    const map = new Map();
    for (const item of [...(Array.isArray(left) ? left : []), ...(Array.isArray(right) ? right : [])]) {
      if (!item || !item.id) continue;
      const id = String(item.id);
      const prior = map.get(id);
      if (!prior || Number(item.updatedAt || 0) >= Number(prior.updatedAt || 0)) map.set(id, item);
    }
    return [...map.values()].slice(-250);
  }
  function mergeWorkspace(left, right) {
    const a = left && typeof left === 'object' ? left : {};
    const b = right && typeof right === 'object' ? right : {};
    return {
      tasks: mergeList(a.tasks, b.tasks),
      events: mergeList(a.events, b.events),
      notes: mergeList(a.notes, b.notes),
      updatedAt: Math.max(Number(a.updatedAt || 0), Number(b.updatedAt || 0), Date.now())
    };
  }
  function syncWorkspaceIntoAccount() {
    if (!room || typeof S === 'undefined' || !S || !S.loggedIn) return;
    const now = Date.now(), workspace = room.workspace || {};
    if (!Array.isArray(S.tasks)) S.tasks = [];
    if (!Array.isArray(S.events)) S.events = [];
    if (!Array.isArray(S.notes)) S.notes = [];
    if (!S.collaboration || typeof S.collaboration !== 'object') S.collaboration = {};
    if (!S.collaboration.sharedWorkspaces || typeof S.collaboration.sharedWorkspaces !== 'object') S.collaboration.sharedWorkspaces = {};
    const roomCode = code();
    (workspace.tasks || []).forEach(shared => {
      const localId = 'collab:' + roomCode + ':' + shared.id;
      let local = S.tasks.find(item => item && item.collaborationRoomCode === roomCode && item.collaborationItemId === shared.id);
      if (!local) {
        local = { id: localId, n: Number(S.next || 1), title: shared.title, createdAt: now, updatedAt: Number(shared.updatedAt || now), src: 'Collaboration', pri: shared.priority || 'Medium', due: shared.due || '', due_at: shared.due || '', completed_at: shared.done ? Number(shared.updatedAt || now) : 0, completedAt: shared.done ? Number(shared.updatedAt || now) : 0, dismissed_at: 0, prog: shared.done ? 100 : 0, done: !!shared.done, notes: '', links: [], sid: '', collaborationRoomCode: roomCode, collaborationItemId: shared.id };
        S.next = Math.max(Number(S.next || 1), local.n + 1);
        S.tasks.push(local);
      } else if (Number(shared.updatedAt || 0) >= Number(local.updatedAt || 0)) {
        Object.assign(local, { title: shared.title, pri: shared.priority || 'Medium', due: shared.due || '', due_at: shared.due || '', done: !!shared.done, prog: shared.done ? 100 : 0, completed_at: shared.done ? Number(shared.updatedAt || now) : 0, completedAt: shared.done ? Number(shared.updatedAt || now) : 0, updatedAt: Number(shared.updatedAt || now) });
      }
    });
    (workspace.events || []).forEach(shared => {
      let local = S.events.find(item => item && item.collaborationRoomCode === roomCode && item.collaborationItemId === shared.id);
      if (!local) {
        local = { id: 'collab:' + roomCode + ':' + shared.id, title: shared.title, date: shared.date || '', time: shared.time || '', location: shared.location || '', createdAt: now, updatedAt: Number(shared.updatedAt || now), collaborationRoomCode: roomCode, collaborationItemId: shared.id };
        S.events.push(local);
      } else if (Number(shared.updatedAt || 0) >= Number(local.updatedAt || 0)) Object.assign(local, { title: shared.title, date: shared.date || '', time: shared.time || '', location: shared.location || '', updatedAt: Number(shared.updatedAt || now) });
    });
    (workspace.notes || []).forEach(shared => {
      let local = S.notes.find(item => item && item.collaborationRoomCode === roomCode && item.collaborationItemId === shared.id);
      if (!local) {
        local = { id: 'collab:' + roomCode + ':' + shared.id, title: shared.title, body: shared.body || '', ts: now, updatedAt: Number(shared.updatedAt || now), collaborationRoomCode: roomCode, collaborationItemId: shared.id };
        S.notes.push(local);
      } else if (Number(shared.updatedAt || 0) >= Number(local.updatedAt || 0)) Object.assign(local, { title: shared.title, body: shared.body || '', updatedAt: Number(shared.updatedAt || now) });
    });
    S.collaboration.sharedWorkspaces[roomCode] = clone(room);
    if (typeof save === 'function') save();
  }
  function persistSharedWorkspace() {
    if (!room) return;
    saveRoom();
    syncWorkspaceIntoAccount();
    renderWorkspace();
  }
  function channelName(roomCode) { return 'lifelink-collaboration-' + roomCode; }
  function randomCode() {
    const alphabet = 'ABCDEFGHJKLMNPQRSTUVWXYZ23456789';
    const bytes = root.crypto.getRandomValues(new Uint8Array(12));
    return Array.from(bytes, byte => alphabet[byte % alphabet.length]).join('');
  }
  function inviteUrl(roomCode) {
    const url = new URL(root.location.href);
    url.searchParams.set('collab', roomCode);
    url.hash = '';
    return url.toString();
  }
  function participantList() {
    if (!channel) return [];
    const state = channel.presenceState ? channel.presenceState() : {};
    const result = [];
    Object.values(state || {}).forEach(entries => (entries || []).forEach(entry => {
      if (entry && entry.userId && !result.some(item => item.userId === entry.userId))
        result.push({ userId: String(entry.userId), email: cleanEmail(entry.email), name: String(entry.name || entry.email || 'Participant').slice(0, 100), host: entry.host === true });
    }));
    return result;
  }
  function allowed(email) {
    if (!host || !room || !Array.isArray(room.invitedEmails) || !room.invitedEmails.length) return true;
    return room.invitedEmails.includes(cleanEmail(email));
  }
  function signal(type, to, payload) {
    if (!channel || closed) return;
    const message = { type, room: code(), from: user.id, to: to || '', payload: payload || {}, at: Date.now() };
    channel.send({ type: 'broadcast', event: 'signal', payload: message }).catch(error => console.warn('Collaboration signal failed', error));
  }
  function sendData(peerId, payload) {
    const record = peers.get(peerId);
    if (!record || record.dataChannel.readyState !== 'open') return false;
    const raw = JSON.stringify(payload);
    if (raw.length > MAX_MESSAGE) return false;
    try { record.dataChannel.send(raw); return true; } catch (_) { return false; }
  }
  function sendWorkspace(peerId) {
    if (!room) return;
    sendData(peerId, { type: 'workspace', workspace: room.workspace, sentAt: Date.now() });
  }
  function sendWorkspaceToAll() {
    if (!room || closed) return;
    for (const peerId of peers.keys()) sendWorkspace(peerId);
  }
  function handleData(peerId, raw) {
    if (typeof raw !== 'string' || raw.length > MAX_MESSAGE) return;
    let message;
    try { message = JSON.parse(raw); } catch (_) { return; }
    if (!message || typeof message !== 'object') return;
    if (message.type === 'workspace' && message.workspace && typeof message.workspace === 'object') {
      room.workspace = mergeWorkspace(room.workspace, message.workspace);
      room.updatedAt = Date.now();
      persistSharedWorkspace();
      // Relay the merged result so every participant converges on the same shared copy.
      for (const id of peers.keys()) if (id !== peerId) sendWorkspace(id);
    } else if (message.type === 'chat' && typeof message.text === 'string') {
      appendChat({ id: uid(), userId: peerId, name: String(message.name || 'Participant').slice(0, 80), text: message.text.slice(0, 1200), at: Date.now() }, false);
    } else if (message.type === 'request-workspace') {
      sendWorkspace(peerId);
    }
  }
  function createPeer(peer, initiator) {
    if (!peer || !peer.userId || peer.userId === user.id || peers.has(peer.userId) || peers.size >= MAX_PEERS) return null;
    if (!allowed(peer.email)) {
      signal('rejected', peer.userId, { reason: 'The host has not invited this account.' });
      return null;
    }
    const pc = new RTCPeerConnection({ iceServers: [
      { urls: 'stun:stun.l.google.com:19302' },
      { urls: 'stun:stun.cloudflare.com:3478' }
    ] });
    const record = { pc, dataChannel: null, email: peer.email, name: peer.name, video: null };
    peers.set(peer.userId, record);
    if (localStream) localStream.getTracks().forEach(track => pc.addTrack(track, localStream));
    // The host relays participant screen streams to the rest of the room.
    if (host) for (const [sourceId, stream] of remoteStreams) {
      if (sourceId !== peer.userId) stream.getTracks().forEach(track => {
        if (!pc.getSenders().some(sender => sender.track && sender.track.id === track.id)) pc.addTrack(track, stream);
      });
    }
    pc.onicecandidate = event => { if (event.candidate) signal('ice', peer.userId, { candidate: event.candidate }); };
    pc.ontrack = event => {
      const stream = event.streams && event.streams[0];
      if (stream) showRemoteStream(peer.userId, stream, peer.name);
    };
    pc.ondatachannel = event => attachDataChannel(peer.userId, event.channel);
    pc.onconnectionstatechange = () => {
      if (['failed','closed','disconnected'].includes(pc.connectionState)) {
        if (pc.connectionState !== 'disconnected') removePeer(peer.userId);
        updateStatus();
      }
    };
    if (initiator) attachDataChannel(peer.userId, pc.createDataChannel('lifelink-workspace', { ordered: true }));
    return record;
  }
  function attachDataChannel(peerId, dataChannel) {
    const record = peers.get(peerId); if (!record) return;
    record.dataChannel = dataChannel;
    dataChannel.onopen = () => { updateStatus(); sendWorkspace(peerId); };
    dataChannel.onmessage = event => handleData(peerId, event.data);
    dataChannel.onclose = () => updateStatus();
  }
  async function makeOffer(peer) {
    if (pendingOffer.has(peer.userId) || peers.has(peer.userId)) return;
    pendingOffer.add(peer.userId);
    try {
      const record = createPeer(peer, true); if (!record) return;
      const offer = await record.pc.createOffer();
      await record.pc.setLocalDescription(offer);
      signal('offer', peer.userId, { description: record.pc.localDescription });
    } catch (error) { console.warn('Collaboration offer failed', error); removePeer(peer.userId); }
    finally { pendingOffer.delete(peer.userId); }
  }
  async function receiveSignal(message) {
    if (!message || message.room !== code() || message.from === user.id || (message.to && message.to !== user.id)) return;
    const peer = participantList().find(item => item.userId === message.from) || { userId: message.from, email: '', name: 'Participant' };
    if (message.type === 'rejected') { notify(message.payload?.reason || 'The host declined this invitation.'); return; }
    if (message.type === 'offer') {
      if (!host && room.hostId && message.from !== room.hostId) return;
      if (host && !allowed(peer.email)) { signal('rejected', peer.userId, { reason: 'The host has not invited this account.' }); return; }
      // Reuse an existing connection for screen-share renegotiation; replacing it
      // would tear down the workspace data channel during an active session.
      const record = peers.get(peer.userId) || createPeer(peer, false); if (!record) return;
      try {
        await record.pc.setRemoteDescription(message.payload.description);
        const answer = await record.pc.createAnswer();
        await record.pc.setLocalDescription(answer);
        signal('answer', peer.userId, { description: record.pc.localDescription });
      } catch (error) { console.warn('Collaboration answer failed', error); }
    } else if (message.type === 'answer') {
      const record = peers.get(message.from);
      if (record) try { await record.pc.setRemoteDescription(message.payload.description); } catch (error) { console.warn('Collaboration answer could not be applied', error); }
    } else if (message.type === 'ice') {
      const record = peers.get(message.from);
      if (record && message.payload.candidate) try { await record.pc.addIceCandidate(message.payload.candidate); } catch (_) {}
    } else if (message.type === 'bye') removePeer(message.from);
  }
  function removePeer(peerId) {
    const record = peers.get(peerId); if (!record) return;
    try { record.pc.close(); } catch (_) {}
    peers.delete(peerId);
    remoteStreams.delete(peerId);
    const tile = rootEl && $('#ll-collab-video-' + CSS.escape(peerId), rootEl);
    if (tile) tile.remove();
    updateStatus();
  }
  function showRemoteStream(peerId, stream, name) {
    remoteStreams.set(peerId, stream);
    const videos = $('#ll-collab-videos', rootEl);
    if (!videos) return;
    let tile = $('#ll-collab-video-' + CSS.escape(peerId), rootEl);
    if (!tile) {
      tile = document.createElement('div'); tile.className = 'll-collab-video-tile'; tile.id = 'll-collab-video-' + peerId;
      tile.innerHTML = '<video autoplay playsinline></video><span></span>'; videos.appendChild(tile);
    }
    const video = $('video', tile); video.srcObject = stream;
    $('span', tile).textContent = name || 'Participant';
    // Participants can share too: the host forwards their opt-in stream to the
    // other connected participants. The media remains peer-to-peer and is not stored.
    if (host) for (const [targetId, record] of peers) {
      if (targetId === peerId) continue;
      let changed = false;
      stream.getTracks().forEach(track => {
        if (record.pc.getSenders().some(sender => sender.track && sender.track.id === track.id)) return;
        const sender = record.pc.addTrack(track, stream);
        changed = true;
        track.addEventListener('ended', () => {
          try { record.pc.removeTrack(sender); renegotiate(targetId, record); } catch (_) {}
        }, { once: true });
      });
      if (changed) renegotiate(targetId, record);
    }
  }
  function appendChat(message, send) {
    if (!room) return;
    if (!Array.isArray(room.chat)) room.chat = [];
    room.chat.push(message); room.chat = room.chat.slice(-100);
    const list = $('#ll-collab-chat-list', rootEl);
    if (list) {
      const item = document.createElement('div'); item.className = 'll-collab-chat-item';
      item.innerHTML = '<b>' + esc(message.name) + '</b><p>' + esc(message.text) + '</p>';
      list.appendChild(item); list.scrollTop = list.scrollHeight;
    }
    if (send) for (const id of peers.keys()) sendData(id, { type: 'chat', text: message.text, name: message.name });
    saveRoom();
  }
  function workspaceRows() {
    const workspace = room.workspace || { tasks: [], events: [], notes: [] };
    const tasks = workspace.tasks || [], events = workspace.events || [], notes = workspace.notes || [];
    return {
      taskRows: tasks.map(task => '<label class="ll-collab-task' + (task.done ? ' done' : '') + '"><input type="checkbox" data-collab-task="' + esc(task.id) + '"' + (task.done ? ' checked' : '') + '><span>' + esc(task.title) + '</span><small>' + esc(task.priority || 'Medium') + (task.due ? ' · ' + esc(task.due) : '') + '</small></label>').join('') || '<p class="ll-collab-empty">Shared tasks will appear here.</p>',
      eventRows: events.map(event => '<article class="ll-collab-event"><b>' + esc(event.title) + '</b><span>' + esc(event.date || 'Date not set') + (event.time ? ' · ' + esc(event.time) : '') + '</span></article>').join('') || '<p class="ll-collab-empty">Shared calendar items will appear here.</p>',
      noteRows: notes.map(note => '<article class="ll-collab-note"><b>' + esc(note.title) + '</b><p>' + esc(note.body) + '</p></article>').join('') || '<p class="ll-collab-empty">Shared notes will appear here.</p>',
      people: participantList().map(person => '<span class="ll-collab-person">' + esc(person.name) + (person.host ? ' · Host' : '') + '</span>').join('')
    };
  }
  function paintWorkspaceLists() {
    const rows = workspaceRows();
    const tasks = $('#ll-collab-tasks', rootEl);
    const events = $('#ll-collab-events', rootEl);
    const notes = $('#ll-collab-notes', rootEl);
    if (tasks) tasks.innerHTML = rows.taskRows;
    if (events) events.innerHTML = rows.eventRows;
    if (notes) notes.innerHTML = rows.noteRows;
    return rows;
  }
  function renderWorkspace() {
    if (!rootEl || !room) return;
    // Later syncs only refresh the task, calendar and note lists. Rebuilding
    // the shell stacked a new submit/change/click listener on every update and
    // destroyed live screen-share tiles, chat and in-progress form input.
    if (!$('#ll-collab-shell', rootEl)) {
      const rows = workspaceRows();
      rootEl.innerHTML = '<div id="ll-collab-shell"><header class="ll-collab-head"><div><span class="ll-collab-eyebrow">LIFELINK · LIVE SPACE</span><h1>' + esc(room.name || 'Collaboration Space') + '</h1><p id="ll-collab-status">Connecting…</p></div><div class="ll-collab-head-actions"><button type="button" data-collab="share-screen">Share screen</button><button type="button" data-collab="invite">Invite</button><button type="button" data-collab="leave">Leave</button></div></header><div class="ll-collab-main"><section class="ll-collab-work"><div class="ll-collab-section-head"><div><h2>Shared workspace</h2><p>Changes are saved to each participant’s own LifeLink account.</p></div><span class="ll-collab-sync">Account sync on</span></div><div class="ll-collab-columns"><section><h3>Tasks</h3><div id="ll-collab-tasks">' + rows.taskRows + '</div><form data-collab-form="task"><input name="title" maxlength="180" placeholder="Add a shared task…" required><button type="submit">Add</button></form></section><section><h3>Calendar</h3><div id="ll-collab-events">' + rows.eventRows + '</div><form data-collab-form="event"><input name="title" maxlength="180" placeholder="Event title" required><input name="date" type="date"><button type="submit">Add event</button></form></section><section><h3>Notes</h3><div id="ll-collab-notes">' + rows.noteRows + '</div><form data-collab-form="note"><input name="title" maxlength="180" placeholder="Note title" required><textarea name="body" maxlength="12000" placeholder="Write a shared note…"></textarea><button type="submit">Add note</button></form></section></div></section><aside class="ll-collab-side"><section><h2>People here</h2><div id="ll-collab-people">' + (rows.people || '<p class="ll-collab-empty">Waiting for participants…</p>') + '</div></section><section><h2>Screen sharing</h2><div id="ll-collab-videos"><p class="ll-collab-empty">Shared screens appear here when someone starts sharing.</p></div></section><section><h2>Conversation</h2><div id="ll-collab-chat-list">' + (room.chat || []).map(item => '<div class="ll-collab-chat-item"><b>' + esc(item.name) + '</b><p>' + esc(item.text) + '</p></div>').join('') + '</div><form data-collab-form="chat"><input name="text" maxlength="1200" placeholder="Message everyone…" required><button type="submit">Send</button></form></section></aside></div></div>';
      bindWorkspace();
    } else {
      paintWorkspaceLists();
    }
    updateStatus();
  }
  function bindWorkspace() {
    if (workspaceEventsBound || !rootEl) return;
    workspaceEventsBound = true;
    rootEl.addEventListener('submit', event => {
      const form = event.target.closest('form[data-collab-form]'); if (!form) return;
      event.preventDefault();
      const data = new FormData(form), type = form.dataset.collabForm, now = Date.now();
      if (type === 'chat') {
        const text = String(data.get('text') || '').trim(); if (!text) return;
        appendChat({ id: uid(), userId: user.id, name: user.user_metadata?.full_name || user.email, text, at: now }, true);
      } else {
        if (!room.workspace) room.workspace = { tasks: [], events: [], notes: [], updatedAt: now };
        if (type === 'task') room.workspace.tasks.push({ id: uid(), title: String(data.get('title') || '').trim().slice(0, 180), done: false, priority: 'Medium', due: '', updatedAt: now });
        if (type === 'event') room.workspace.events.push({ id: uid(), title: String(data.get('title') || '').trim().slice(0, 180), date: String(data.get('date') || '').slice(0, 20), time: '', location: '', updatedAt: now });
        if (type === 'note') room.workspace.notes.push({ id: uid(), title: String(data.get('title') || '').trim().slice(0, 180), body: String(data.get('body') || '').slice(0, 12000), updatedAt: now });
        room.workspace.updatedAt = now; form.reset(); persistSharedWorkspace(); broadcastWorkspace();
      }
    });
    rootEl.addEventListener('change', event => {
      const checkbox = event.target.closest('[data-collab-task]'); if (!checkbox) return;
      const task = (room.workspace.tasks || []).find(item => item.id === checkbox.dataset.collabTask);
      if (task) { task.done = checkbox.checked; task.updatedAt = Date.now(); room.workspace.updatedAt = task.updatedAt; persistSharedWorkspace(); broadcastWorkspace(); }
    });
    rootEl.addEventListener('click', event => {
      const button = event.target.closest('[data-collab]'); if (!button) return;
      if (button.dataset.collab === 'leave') close();
      if (button.dataset.collab === 'share-screen') shareScreen();
      if (button.dataset.collab === 'invite') showInviteDialog();
    });
  }
  function broadcastWorkspace() {
    const snapshot = JSON.stringify(room.workspace || {});
    if (snapshot === lastSent) return;
    lastSent = snapshot;
    for (const id of peers.keys()) sendWorkspace(id);
  }
  function updateStatus() {
    if (!rootEl) return;
    const status = $('#ll-collab-status', rootEl);
    if (status) status.textContent = (host ? 'Hosting' : 'Connected') + ' · ' + (peers.size + 1) + ' participant(s) · ' + (channel ? 'Live sync active' : 'Offline');
    const people = $('#ll-collab-people', rootEl);
    if (people) people.innerHTML = participantList().map(person => '<span class="ll-collab-person">' + esc(person.name) + (person.host ? ' · Host' : '') + '</span>').join('') || '<p class="ll-collab-empty">Waiting for participants…</p>';
  }
  async function shareScreen() {
    if (!root.navigator.mediaDevices || !root.navigator.mediaDevices.getDisplayMedia) { notify('Screen sharing is not supported in this browser.'); return; }
    try {
      localStream = await root.navigator.mediaDevices.getDisplayMedia({ video: { frameRate: 15 }, audio: false });
      localStream.getVideoTracks().forEach(track => track.addEventListener('ended', () => {
        localStream = null;
        for (const [peerId, record] of peers) {
          record.pc.getSenders().filter(sender => sender.track && sender.track.kind === 'video').forEach(sender => record.pc.removeTrack(sender));
          renegotiate(peerId, record);
        }
        updateStatus();
      }));
      for (const [peerId, record] of peers) {
        localStream.getTracks().forEach(track => record.pc.addTrack(track, localStream));
        renegotiate(peerId, record);
      }
      notify('Screen sharing started. Your browser controls who can see it.');
    } catch (error) { if (error.name !== 'NotAllowedError') notify('Screen sharing could not start: ' + error.message); }
  }
  async function renegotiate(peerId, record) {
    try {
      const offer = await record.pc.createOffer();
      await record.pc.setLocalDescription(offer);
      signal('offer', peerId, { description: record.pc.localDescription });
    } catch (error) { console.warn('Collaboration renegotiation failed', error); }
  }
  function showInviteDialog() {
    const url = inviteUrl(code());
    const emails = room.invitedEmails || [];
    const input = root.prompt('Invite specific LifeLink accounts by email (comma-separated). Leave blank to allow anyone with the private invite link.', emails.join(', '));
    if (input === null) return;
    const selected = [...new Set(input.split(/[,\n;]/).map(cleanEmail).filter(validEmail))].slice(0, 30);
    room.invitedEmails = selected;
    room.updatedAt = Date.now(); saveRoom();
    root.navigator.clipboard?.writeText(url).then(() => notify('Invite link copied. Share it only with the people you selected.')).catch(() => notify('Invite link: ' + url));
    broadcastPresence();
  }
  function broadcastPresence() {
    if (channel && user) channel.track({ userId: user.id, email: cleanEmail(user.email), name: user.user_metadata?.full_name || user.email, host, joinedAt: Date.now() });
    updateStatus();
  }
  async function connect(roomCode, isHost, roomData) {
    if (!root.isSecureContext && root.location.hostname !== 'localhost') throw new Error('Collaboration requires a secure HTTPS connection.');
    user = await sessionUser();
    if (!root.RTCPeerConnection) throw new Error('This browser does not support peer-to-peer collaboration.');
    host = isHost; room = roomData; room.code = roomCode; closed = false;
    channel = supabaseClient.channel(channelName(roomCode), { config: { broadcast: { self: false }, presence: { key: user.id } } });
    channel.on('broadcast', { event: 'signal' }, event => receiveSignal(event.payload));
    channel.on('presence', { event: 'sync' }, () => {
      if (!host) {
        const hostPresence = participantList().find(person => person.host);
        if (hostPresence) room.hostId = hostPresence.userId;
      }
      updateStatus();
      if (host) participantList().filter(person => !person.host && !peers.has(person.userId)).forEach(person => makeOffer(person));
    });
    channel.on('presence', { event: 'join' }, event => {
      const person = (event.newPresences || [])[0];
      if (host && person && person.userId !== user.id) makeOffer(person);
    });
    await new Promise((resolve, reject) => {
      const timeout = setTimeout(() => reject(new Error('Collaboration service did not connect. Try again.')), 12000);
      channel.subscribe(status => {
        if (status === 'SUBSCRIBED') { clearTimeout(timeout); broadcastPresence(); resolve(); }
        if (status === 'CHANNEL_ERROR' || status === 'TIMED_OUT' || status === 'CLOSED') { clearTimeout(timeout); reject(new Error('Could not connect to the LifeLink collaboration service.')); }
      });
    });
    root.addEventListener('beforeunload', onUnload);
    // Supabase Realtime maintains its own transport heartbeat. Do not re-track
    // presence every few seconds: that creates unnecessary billable messages.
    // This low-frequency check is only a recovery path for missed workspace sends.
    heartbeat = setInterval(() => {
      const snapshot = JSON.stringify(room.workspace || {});
      if (snapshot !== lastSent) broadcastWorkspace();
    }, HEARTBEAT_MS);
    renderWorkspace();
    if (host) { syncWorkspaceIntoAccount(); }
    else signal('request-workspace', room.hostId, {});
  }
  function onUnload() { if (channel) channel.untrack(); }
  async function start() {
    if (closed === false) return;
    if (uiBusy) return;
    uiBusy = true;
    try {
      user = await sessionUser();
      const suggested = new URL(root.location.href).searchParams.get('collab') || '';
      const invite = root.prompt('Who would you like to collaborate with? Enter LifeLink account emails separated by commas. Leave blank to share using a private invite link.', '');
      if (invite === null) return;
      const invitedEmails = [...new Set(invite.split(/[,\n;]/).map(cleanEmail).filter(validEmail))].slice(0, 30);
      const roomCode = randomCode();
      const includeCurrent = root.confirm('Include your current LifeLink tasks, calendar events and notes in this shared workspace? Only those three categories are copied. Browser Vault passwords, cookies, autofill and payment details are never shared.');
      const roomData = { code: roomCode, name: 'Shared LifeLink workspace', hostId: user.id, hostEmail: cleanEmail(user.email), invitedEmails, workspace: includeCurrent ? makeWorkspace() : { tasks: [], events: [], notes: [], updatedAt: Date.now() }, chat: [], createdAt: Date.now(), updatedAt: Date.now() };
      await connect(roomCode, true, roomData);
      const url = inviteUrl(roomCode);
      try { await root.navigator.clipboard.writeText(url); notify('Collaboration space created. Invite link copied.'); }
      catch (_) { notify('Collaboration space created. Invite link: ' + url); }
    } catch (error) { notify(error.message || 'Collaboration Mode could not start.'); await close(); }
    finally { uiBusy = false; }
  }
  async function join(roomCode) {
    if (closed === false || uiBusy) return;
    uiBusy = true;
    try {
      const codeValue = String(roomCode || '').trim().toUpperCase().replace(/[^A-Z2-9]/g, '').slice(0, 12);
      if (!/^[A-HJ-NP-Z2-9]{12}$/.test(codeValue)) throw new Error('That collaboration invite code is invalid.');
      const stored = getStoredRoom(codeValue) || { code: codeValue, name: 'Shared LifeLink workspace', hostId: '', hostEmail: '', invitedEmails: [], workspace: { tasks: [], events: [], notes: [], updatedAt: Date.now() }, chat: [] };
      await connect(codeValue, false, stored);
      notify('You joined the shared LifeLink workspace.');
    } catch (error) { notify(error.message || 'Could not join the collaboration space.'); await close(); }
    finally { uiBusy = false; }
  }
  async function close() {
    closed = true;
    workspaceEventsBound = false;
    if (heartbeat) clearInterval(heartbeat); heartbeat = null;
    if (localStream) localStream.getTracks().forEach(track => track.stop()); localStream = null;
    for (const peerId of peers.keys()) { if (channel) { const message = { type: 'bye', room: code(), from: user && user.id, to: peerId, payload: {}, at: Date.now() }; try { channel.send({ type: 'broadcast', event: 'signal', payload: message }); } catch (_) {} } removePeer(peerId); }
    if (channel) { try { await channel.untrack(); await supabaseClient.removeChannel(channel); } catch (_) {} }
    channel = null; root.removeEventListener('beforeunload', onUnload);
    if (rootEl) rootEl.remove();
    rootEl = null; room = null; user = null; host = false; lastSent = '';
    root.document.body.classList.remove('ll-collab-open');
  }
  function show() {
    if (rootEl) return;
    rootEl = document.createElement('section');
    rootEl.id = 'll-collab-root';
    root.document.body.appendChild(rootEl);
    root.document.body.classList.add('ll-collab-open');
    renderChooser();
  }
  function renderChooser() {
    rootEl.innerHTML = '<div class="ll-collab-chooser"><div class="ll-collab-card"><span class="ll-collab-eyebrow">LIFELINK · COLLABORATION</span><h1>Work together, live.</h1><p>Start a shared space, invite people, share your screen and keep one workspace in sync across everyone’s LifeLink account.</p><div class="ll-collab-actions"><button type="button" data-collab-start>Host a collaboration</button><button type="button" data-collab-join>Join with invite code</button><button type="button" data-collab-close>Back to LifeLink</button></div><small>Screen sharing starts only when you explicitly choose a screen or window. Your Browser Vault passwords, cookies and payment details are never shared.</small></div></div>';
    $('[data-collab-start]', rootEl).addEventListener('click', start);
    $('[data-collab-join]', rootEl).addEventListener('click', () => {
      const value = new URL(root.location.href).searchParams.get('collab') || root.prompt('Enter the 12-character LifeLink collaboration invite code:');
      if (value) join(value);
    });
    $('[data-collab-close]', rootEl).addEventListener('click', close);
    const invite = new URL(root.location.href).searchParams.get('collab');
    if (invite) $('[data-collab-join]', rootEl).textContent = 'Join invited workspace';
  }
  function open() { show(); }
  root.LifeLinkCollaboration = Object.freeze({ version: VERSION, open, close, start, join, mergeWorkspace, mergeList });
})(window);
