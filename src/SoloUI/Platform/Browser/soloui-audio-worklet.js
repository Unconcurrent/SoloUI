class SoloUIOutput extends AudioWorkletProcessor {
  constructor() {
    super();
    this.blocks = [];
    this.offset = 0;
    this.started = false;
    this.port.onmessage = ({ data }) => {
      if (data.framePort) {
        this.framePort = data.framePort;
        this.framePort.onmessage = ({ data: frame }) => this.receive(frame);
      } else this.receive(data);
    };
    this.framePort = this.port;
  }

  receive(data) {
    if (data.start) this.started = true;
    else this.blocks.push(data);
  }

  process(inputs, outputs) {
    const [left, right] = outputs[0];
    if (!this.started) return true;
    for (let frame = 0; frame < left.length && this.blocks.length > 0; frame++) {
      const block = this.blocks[0];
      left[frame] = block.buffer[this.offset++];
      right[frame] = block.buffer[this.offset++];
      if (this.offset === block.frames * 2) {
        this.blocks.shift();
        this.offset = 0;
        this.framePort.postMessage(block, [block.buffer.buffer]);
      }
    }
    return true;
  }
}

registerProcessor("soloui-output", SoloUIOutput);
