import { EventEmitter } from 'node:events';
import { TextDecoder } from 'node:util';

/** CDP over the extra pipes of an owned --remote-debugging-pipe child.
 * close() closes this transport, not the child process. The caller owns the child.
 */
export function createChromiumPipe(child, options = {}) {
  const { timeout = 15000, maxFrameBytes = 32 * 1024 * 1024 } = options;
  if (!Number.isInteger(timeout) || timeout <= 0 || timeout > 2147483647) {
    throw new TypeError('timeout must be a positive timer-safe integer');
  }
  if (!Number.isSafeInteger(maxFrameBytes) || maxFrameBytes <= 0) {
    throw new TypeError('maxFrameBytes must be a positive safe integer');
  }
  const writer = child?.stdio?.[3];
  const reader = child?.stdio?.[4];
  if (!writer?.write || !reader?.on || !child?.on) {
    throw new TypeError('Chromium stdio pipes 3 and 4 are required');
  }

  const client = new EventEmitter();
  const pending = new Map();
  const listeners = [];
  const decoder = new TextDecoder('utf-8', { fatal: true });
  let nextId = 0;
  let closed;
  let buffer = Buffer.alloc(0);
  let length = 0;

  function listen(emitter, event, handler) {
    emitter.on(event, handler);
    listeners.push([emitter, event, handler]);
  }

  function finish(error) {
    if (closed) return;
    closed = error;
    for (const [emitter, event, handler] of listeners) emitter.removeListener(event, handler);
    listeners.length = 0;
    buffer = Buffer.alloc(0);
    length = 0;
    for (const entry of pending.values()) {
      clearTimeout(entry.timer);
      entry.reject(new Error(`CDP command ${entry.label} failed: ${error.message}`));
    }
    pending.clear();
    writer.destroy();
    reader.destroy();
    client.emit('close', error);
  }

  const pipeFailure = () => finish(new Error('Chromium pipe closed or failed'));
  const protocolFailure = () => finish(new Error('Invalid Chromium protocol frame'));

  function dispatch(message) {
    if (!message || typeof message !== 'object' || Array.isArray(message)) {
      protocolFailure();
      return;
    }
    if (Object.hasOwn(message, 'id')) {
      if (!Number.isSafeInteger(message.id) || message.id <= 0
          || Object.hasOwn(message, 'result') === Object.hasOwn(message, 'error')) {
        protocolFailure();
        return;
      }
      const entry = pending.get(message.id);
      if (!entry) return; // A late response to a timed-out command.
      pending.delete(message.id);
      clearTimeout(entry.timer);
      if (Object.hasOwn(message, 'error')) {
        entry.reject(new Error(`CDP command ${entry.label} failed`));
      } else {
        entry.resolve(message.result);
      }
    } else if (typeof message.method === 'string') {
      client.emit('event', message);
    } else {
      protocolFailure();
    }
  }

  function receive(chunk) {
    let offset = 0;
    while (!closed && offset < chunk.length) {
      const delimiter = chunk.indexOf(0, offset);
      const end = delimiter === -1 ? chunk.length : delimiter;
      const size = end - offset;
      if (length + size > maxFrameBytes) {
        finish(new Error('Chromium frame exceeds size limit'));
        return;
      }
      if (length + size > buffer.length) {
        const capacity = Math.min(maxFrameBytes, Math.max(length + size, buffer.length * 2, 4096));
        const grown = Buffer.allocUnsafe(capacity);
        buffer.copy(grown, 0, 0, length);
        buffer = grown;
      }
      chunk.copy(buffer, length, offset, end);
      length += size;
      if (delimiter === -1) return;
      let message;
      try {
        message = JSON.parse(decoder.decode(buffer.subarray(0, length)));
      } catch {
        protocolFailure();
        return;
      }
      length = 0;
      dispatch(message);
      offset = end + 1;
    }
  }

  client.command = async (method, params = {}, sessionId = undefined) => {
    if (closed) throw closed;
    const label = typeof method === 'string' && /^[A-Za-z0-9_]+\.[A-Za-z0-9_]+$/.test(method)
      ? method : '(invalid method)';
    if (label === '(invalid method)') throw new TypeError('Invalid CDP command method');
    if (nextId === Number.MAX_SAFE_INTEGER) {
      finish(new Error('Chromium command ID limit reached'));
      throw closed;
    }
    const id = ++nextId;
    let frame;
    try {
      const message = { id, method, params };
      if (sessionId !== undefined) message.sessionId = sessionId;
      frame = JSON.stringify(message) + '\0';
    } catch {
      throw new Error(`Cannot serialize CDP command ${label}`);
    }
    // A user-supplied toJSON can close the client during serialization.
    if (closed) throw closed;
    return new Promise((resolve, reject) => {
      const timer = setTimeout(() => {
        pending.delete(id);
        reject(new Error(`CDP command ${label} timed out`));
      }, timeout);
      pending.set(id, { resolve, reject, timer, label });
      try {
        writer.write(frame, error => {
          // Writable streams can emit their error after invoking this callback.
          // Keep the error listener until that emission has had a chance to run.
          if (error) queueMicrotask(pipeFailure);
        });
      } catch {
        pipeFailure();
      }
    });
  };
  client.close = () => finish(new Error('Chromium pipe closed'));

  listen(child, 'exit', () => finish(new Error('Chromium child exited')));
  listen(child, 'error', () => finish(new Error('Chromium child failed')));
  listen(writer, 'error', pipeFailure);
  listen(writer, 'close', pipeFailure);
  listen(reader, 'error', pipeFailure);
  listen(reader, 'end', pipeFailure);
  listen(reader, 'close', pipeFailure);
  listen(reader, 'data', receive);
  if (child.exitCode != null || child.signalCode != null || writer.destroyed || reader.destroyed || reader.readableEnded) {
    client.close();
  }
  return client;
}
