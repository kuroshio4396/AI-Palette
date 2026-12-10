import { spawn } from 'node:child_process'
import { createInterface } from 'node:readline'
import { fileURLToPath } from 'node:url'

const executable = fileURLToPath(new URL('./native/PaletteHost.exe', import.meta.url))

export class PaletteBridge {
  constructor(settingsPath) {
    this.settingsPath = settingsPath
    this.pending = new Map()
    this.seq = 0
  }
  start() {
    if (this.child) return
    const child = spawn(executable, [this.settingsPath], { windowsHide: true, stdio: ['pipe','pipe','ignore'] })
    this.child = child
    const stop = () => {
      if (this.child !== child) return
      this.child = null
      for (const job of this.pending.values()) job.reject(new Error('本机调色盘组件已退出，请重试。'))
      this.pending.clear()
    }
    child.once('error', stop)
    child.once('exit', stop)
    child.stdin.on('error', stop)
    const reader = createInterface({ input: child.stdout, crlfDelay: Infinity })
    reader.on('line', line => {
      let msg
      try { msg = JSON.parse(line) } catch { return }
      const job = this.pending.get(msg.seq)
      if (!job) return
      this.pending.delete(msg.seq)
      if (msg.error) job.reject(new Error(msg.error))
      else job.resolve(msg.data)
    })
  }
  call(action, input = {}) {
    this.start()
    const seq = ++this.seq
    return new Promise((resolve,reject) => {
      this.pending.set(seq, {resolve,reject})
      this.child.stdin.write(JSON.stringify({...input,action,seq})+'\n')
    })
  }
  close() { this.child?.stdin.end(); this.child?.kill() }
}
