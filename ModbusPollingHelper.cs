using System;
using System.Collections.Generic;
using System.Text;

namespace MyProjectsTest
{
    // Modbus 轮询帮助类
    // 作用：按顺序发送队列里的指令，每发一帧，等回复（或超时）再发下一帧
    // 适用：RS-485 半双工场景，防止总线撞车
    internal class ModbusPollingHelper
    {
        // 待发送的指令队列
        private Queue<byte[]> _sendQueue = new Queue<byte[]>();

        // 当前是否正在等待回复
        private bool _waitingReply = false;

        // 超时定时器：等回复等太久也算失败，继续下一帧
        private System.Timers.Timer _timeoutTimer;

        // 超时时间（毫秒），超过这个时间没收到回复就继续下一帧
        private const int ReplyTimeoutMs = 500;

        // 线程锁，防止多线程同时操作队列
        private readonly Lock _lock = new Lock();

        // 发送动作：调用方传入，实际怎么发由外部决定
        private Action<byte[]> _sendAction;

        // 轮询是否正在运行
        public bool IsRunning { get; private set; }

        // 构造函数
        // 参数 sendAction：外部传进来的"真正发送"的方法
        public ModbusPollingHelper(Action<byte[]> sendAction)
        {
            _sendAction = sendAction ?? throw new ArgumentNullException(nameof(sendAction));
            _timeoutTimer = new System.Timers.Timer(ReplyTimeoutMs)
            {
                AutoReset = false
            }
            ;
            _timeoutTimer.Elapsed += OnTimeout;
        }

        // 启动轮询
        public void Start()
        {
            lock (_lock)
            {
                if (IsRunning) return;
                IsRunning = true;
            }
            SendNext();
        }

        // 停止轮询
        public void Stop()
        {
            lock (_lock)
            {
                IsRunning = false;
                _sendQueue.Clear();
                _waitingReply = false;
            }
            _timeoutTimer.Stop();
        }

        // 添加一条待发送的指令
        public void Enqueue(byte[] frame)
        {
            bool shouldStart;
            lock (_lock)
            {
                _sendQueue.Enqueue(frame);
                shouldStart = IsRunning && !_waitingReply;
            }
            //如果当前空闲且没在等回复，立刻发
            if (shouldStart) SendNext();
        }

        // 通知："回复收到了"，可以发下一帧了
        // 由外部在收到数据时调用
        public void NotifyReplyReceived()
        {
            lock (_lock)
            {
                if (!_waitingReply) return;
                _waitingReply = false;
            }
            _timeoutTimer.Stop();
            // 继续发下一帧
            SendNext();
        }

        // 发送下一帧（内部方法）
        private void SendNext()
        {
            byte[] frame;
            lock (_lock)
            {
                // 如果不在运行，停止
                if (!IsRunning) return;
                // 队列为空，停止轮询
                if (_sendQueue.Count == 0)
                {
                    IsRunning = false;
                    return;
                }
                // 取一帧
                frame = _sendQueue.Dequeue();
                // 标记为"等待回复"
                _waitingReply = true;
            }
            // 发出去
            _sendAction?.Invoke(frame);
            // 启动超时定时器
            _timeoutTimer.Stop();
            _timeoutTimer.Start();
        }

        // 超时处理：等太久没回复，跳过这一帧
        private void OnTimeout(object sender, System.Timers.ElapsedEventArgs e)
        {
            bool shouldContinue;
            lock (_lock)
            {
                if (!_waitingReply) return;
                // 超时，取消等待
                _waitingReply = false;
                shouldContinue = IsRunning;
            }
            // 超时也算这一帧结束，发下一帧
            if (shouldContinue) SendNext();
        }
    }
}