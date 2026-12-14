export function createAudioPlayers(ensureWorker, preparePlayback, pageOutput, api) {
  const playAction = 0;
  const pauseAction = 1;
  const players = new Map();
  const inputs = new Map();

  function error(Error, Message) { return JSON.stringify({ Error, Message }); }
  const unavailable = () => error(1, "The browser audio worker retired.");
  const activation = () => error(2, "Audio requires an active browser playback context.");
  const canceled = () => error(3, "The audio request was canceled.");

  function post(owner, command) {
    if (!owner?.retired) owner?.send(command).catch(() => {});
  }

  async function execute(player, operation, command, transfer = [], play = false) {
    const state = players.get(player);
    if (!state) return unavailable();
    const request = { play, sent: false, canceled: false };
    state.commands.set(operation, request);
    try {
      const active = !play || await preparePlayback();
      if (request.canceled) return canceled();
      if (!active) return activation();
      if (state !== players.get(player)) return unavailable();
      request.sent = true;
      const reply = await state.owner.send({ ...command, player, operation }, transfer);
      return reply.reply ?? error(1, reply.error ?? "The browser audio worker retired.");
    } finally {
      state.commands.delete(operation);
    }
  }

  async function closePlayer(player) {
    const state = players.get(player);
    if (!state) return;
    players.delete(player);
    await state.owner.send({ command: "playerClose", player });
  }

  function cancelOperation(state, player, operation, request) {
    request.canceled = true;
    if (request.sent) post(state.owner, { command: "playerCancel", player, operation });
  }

  const methods = {
    async openPlayer(player) {
      const owner = ensureWorker();
      if (!owner) return pageOutput() ? -1 : 0;
      const state = { owner, commands: new Map() };
      players.set(player, state);
      try {
        const result = await owner.send({ command: "playerOpen", player });
        state.opened = result.opened === true && players.get(player) === state;
        return state.opened ? 1 : pageOutput() ? -1 : 0;
      } finally {
        if (!state.opened && players.get(player) === state) players.delete(player);
      }
    },
    closePlayer,
    cancelPlayer(player, operation) {
      if (operation === 0) {
        closePlayer(player).catch(() => {});
        return;
      }
      const state = players.get(player);
      const request = state?.commands.get(operation);
      if (!request) return;
      cancelOperation(state, player, operation, request);
    },
    loadStreamPlayer(player, operation, address) {
      return execute(player, operation, { command: "playerLoadStream", address });
    },
    loadEncodedPlayer(player, operation, bytes, repeat) {
      const data = new Uint8Array(bytes);
      return execute(player, operation, { command: "playerLoadEncoded", data, repeat }, [data.buffer]);
    },
    loadPcmPlayer(player, operation, input, rate, channels, duration, canSeek) {
      const state = players.get(player);
      if (!state) return Promise.resolve(unavailable());
      inputs.set(input, state.owner);
      return execute(player, operation, { command: "playerLoadPcm", input, rate, channels, duration, canSeek });
    },
    sendPlayer(player, operation, action, value) {
      return execute(player, operation, { command: "playerRun", action, value }, [], action === playAction);
    },
    changePlayer(player, action, value) {
      const state = players.get(player);
      if (!state) return;
      if (action === pauseAction) {
        for (const [operation, request] of state.commands) {
          if (request.play) cancelOperation(state, player, operation, request);
        }
      }
      post(state.owner, { command: "playerChange", player, action, value });
    },
    inputReply(input, request, bytes, value, error, message) {
      const owner = inputs.get(input);
      if (!owner || owner.retired) return;
      const samples = bytes == null ? null : new Uint8Array(bytes);
      owner.notify({ inputReply: request, samples, value, error, message }, samples ? [samples.buffer] : []);
    },
    forgetInput(input) { inputs.delete(input); },
  };

  const events = {
    player(owner, id, snapshot) {
      if (players.get(id)?.owner === owner) api.ReceivePlayer(id, snapshot);
    },
    read(owner, input, request, frames, seek) {
      if (inputs.get(input) === owner) api.ReadWorkerInput(input, request, frames, seek);
    },
    cancel(owner, input, request) {
      if (inputs.get(input) === owner) api.CancelWorkerInput(input, request);
    },
    stopped(owner) {
      for (const [id, state] of players) {
        if (state.owner === owner) {
          players.delete(id);
          if (state.opened) api.WorkerPlayerLost(id);
        }
      }
      for (const [id, worker] of inputs) if (worker === owner) inputs.delete(id);
    },
  };
  return { methods, events };
}
