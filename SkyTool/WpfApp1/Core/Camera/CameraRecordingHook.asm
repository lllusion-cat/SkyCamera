; Native recorder configuration separated from the game render limit. No frame copying,
; clock changes, synthetic frames, or replacement recording UI.
.code
record_fps PROC
    cmp eax, 30
    mov ecx, 30
    cmovb ecx, eax
    pushfq
    push rax
    push rdx
    push r8
    push r9
    push r10
    push r11
    mov r11, 1111222233334444h ; mailbox
    mov rax, 1111222233335555h ; context global
    cmp [rax], rsi
    jne fps_done
    cmp [r11+8], rsi
    jne fps_done
    ; Repeated capture preparation within one recording retains its frozen FPS.
    cmp [r11+32], rdi
    jne fps_new
    cmp dword ptr [r11+44], 1
    je fps_frozen
fps_new:
    cmp dword ptr [r11+44], 0
    jne fps_done
    mov r10d, [r11]
    cmp r10d, 30
    je fps_allowed
    cmp r10d, 60
    je fps_allowed
    cmp r10d, 90
    je fps_allowed
    cmp r10d, 120
    je fps_allowed
    cmp r10d, 144
    je fps_allowed
    cmp r10d, 165
    je fps_allowed
    cmp r10d, 240
    jne fps_done
fps_allowed:
    mov rax, 1111222233336666h ; context type
    cmp [rsi], rax
    jne fps_done
    mov rax, [rsi+330h]
    test rax, rax
    jz fps_done
    add rax, 30h
    cmp [r11+16], rax
    jne fps_done
    mov rdx, 1111222233337777h ; local player type
    cmp [rax], rdx
    jne fps_done
    cmp byte ptr [rax+0b930h], 1
    jne fps_done
    mov rax, [rsi+1c0h]
    test rax, rax
    jz fps_done
    cmp [r11+24], rax
    jne fps_done
    mov edx, [rax+17c0h]
    sub edx, [r11+4]
    cmp edx, 240
    ja fps_done
    mov rax, [rsi+88h]
    test rax, rax
    jz fps_done
    mov rax, [rax+190h]
    test rax, rax
    jz fps_done
    mov edx, [rax+4b4h]
    cmp edx, 15
    jb fps_done
    cmp edx, 1000
    ja fps_done
    mov [r11+72], rax
    mov [r11+48], edx
    mov [r11+40], r10d
    ; 每段录像冻结自己的时长。关闭开关或调整档位只影响下一段。
    mov eax, [r11+116]
    cmp eax, 3600
    je fps_duration
    cmp eax, 7200
    je fps_duration
    cmp eax, 10800
    je fps_duration
    cmp eax, 21600
    je fps_duration
    cmp eax, 43200
    je fps_duration
    xor eax, eax
fps_duration:
    mov [r11+120], eax
    mov [r11+32], rdi
    mov dword ptr [r11+68], 0
    inc dword ptr [r11+56]
fps_frozen:
    mov ecx, [r11+40]
fps_done:
    pop r11
    pop r10
    pop r9
    pop r8
    pop rdx
    pop rax
    popfq
    db 0ffh,25h,0,0,0,0
    dq 1111222233338888h ; FPS continuation
record_fps ENDP

record_limit PROC
    pushfq
    push rax
    push r10
    push r11
    mov r11, 1111222233334444h
    cmp [r11+8], rsi
    jne limit_native
    cmp [r11+32], rdi
    jne limit_native
    ; This path runs only after successful native capture initialization.
    ; Keep the native window/configuration unchanged. Passing an encoder rate
    ; through the settings setter also changes native capture/UI policy.
    ; Skip the recording-only cap setter instead of fighting it every frame.
    mov edx, [r11+48]
    mov [r11+52], edx
    mov dword ptr [r11+44], 1
    pop r11
    pop r10
    pop rax
    popfq
    db 0ffh,25h,0,0,0,0
    dq 1111222233339999h ; successful native start epilogue, skip cap setter
limit_native:
    pop r11
    pop r10
    pop rax
    popfq
    mov edx, [rdi+94h]
    cmp edx, [rdi+98h]
    db 0ffh,25h,0,0,0,0
    dq 111122223333aaaah ; native conditional branch
record_limit ENDP

record_stop PROC
    pushfq
    push rax
    push r10
    push r11
    mov r11, 1111222233334444h
    cmp [r11+8], rsi
    jne stop_native
    cmp [r11+32], rdi
    jne stop_native
    cmp dword ptr [r11+44], 1
    jne stop_native
    ; No native cap was written. Release ownership without calling its setter.
    ; Retain conflict diagnostics when another writer changed the native cap.
    mov rax, [rsi+88h]
    mov rax, [rax+190h]
    cmp [r11+72], rax
    jne stop_changed
    mov edx, [rax+4b4h]
    cmp edx, [r11+52]
    jne stop_changed
    mov edx, [r11+48]
    mov dword ptr [r11+44], 0
    mov qword ptr [r11+32], 0
    mov dword ptr [r11+40], 0
    inc dword ptr [r11+60]
    pop r11
    pop r10
    pop rax
    popfq
    db 0ffh,25h,0,0,0,0
    dq 111122223333cccch ; native stop after cap restoration, preserve native settings
stop_changed:
    mov dword ptr [r11+44], 0
    mov qword ptr [r11+32], 0
    mov dword ptr [r11+40], 0
    inc dword ptr [r11+64]
    pop r11
    pop r10
    pop rax
    popfq
    db 0ffh,25h,0,0,0,0
    dq 111122223333cccch ; skip native override of a changed limit
stop_native:
    pop r11
    pop r10
    pop rax
    popfq
    mov edx, [rdi+98h]
    cmp [rdi+94h], edx
    db 0ffh,25h,0,0,0,0
    dq 111122223333ddddh ; native stop conditional branch
record_stop ENDP

record_exit PROC
    pushfq
    push r11
    mov r11, 1111222233334444h
    test bl, bl
    jnz exit_done
    cmp [r11+8], rsi
    jne exit_done
    cmp [r11+32], rdi
    jne exit_done
    cmp dword ptr [r11+44], 0
    jne exit_done
    mov qword ptr [r11+32], 0
    mov dword ptr [r11+40], 0
exit_done:
    pop r11
    popfq
    mov eax, ebx
    add rsp, 88h
    db 0ffh,25h,0,0,0,0
    dq 111122223333eeeeh ; native start epilogue
record_exit ENDP

; Native caps >=120 select a refresh-rate policy rather than a literal limit.
; Only the explicit game FPS setting overrides it. Encoder FPS never does.
record_render PROC
    pushfq
    push rax
    push rdx
    push r11
    mov r11, 1111222233334444h
    ; Independent game FPS: literal target in the native render limiter, with
    ; a renewed local-renderer lease. No settings-file or persistent cap write.
    mov eax, [r11+96]
    test eax, eax
    jz render_recording
    cmp [r11+104], rsi
    jne render_recording
    mov rax, 1111222233335555h
    mov rax, [rax]
    cmp [r11+8], rax
    jne render_recording
    mov rax, [rax+1c0h]
    cmp [r11+24], rax
    jne render_recording
    mov edx, [rax+17c0h]
    sub edx, [r11+100]
    cmp edx, 240
    ja render_recording
    mov eax, [r11+96]
    cmp eax, 30
    je render_game
    cmp eax, 60
    je render_game
    cmp eax, 90
    je render_game
    cmp eax, 120
    je render_game
    cmp eax, 144
    je render_game
    cmp eax, 165
    je render_game
    cmp eax, 240
    jne render_recording
render_game:
    vcvtsi2sd xmm1, xmm1, eax
    inc dword ptr [r11+112]
render_recording:
    cmp dword ptr [r11+44], 1
    jne render_done
    cmp [r11+72], rsi
    jne render_done
    mov eax, [rsi+4b4h]
    cmp eax, [r11+52]
    jne render_done
    inc dword ptr [r11+80]
    vcvttsd2si eax, xmm1
    mov [r11+84], eax
    ; Observe the effective policy without coupling it to encoder FPS.
    mov [r11+88], eax
render_done:
    pop r11
    pop rdx
    pop rax
    popfq
    vaddsd xmm6, xmm2, xmm0
    cmp byte ptr [rsi+551h], 1
    db 0ffh,25h,0,0,0,0
    dq 111122223333ffffh
record_render ENDP

; Preserve native per-pixel quality without letting the SDK bitrate exceed the
; already validated 120-FPS native calculation at the same resolution.
record_bitrate PROC
    pushfq
    push rax
    push r11
    mov r11, 1111222233334444h
    cmp qword ptr [r11+32], 0
    je bitrate_native
    mov eax, [r11+40]
    cmp r15d, eax
    jne bitrate_native
    mov rax, 1111222233335555h
    mov rax, [rax]
    cmp [r11+8], rax
    jne bitrate_native
    cmp [rax+78h], rsi
    jne bitrate_native
    mov eax, 120
    cmp r15d, eax
    cmovb eax, r15d
    vcvtsi2ss xmm1, xmm1, eax
    jmp bitrate_multiply
bitrate_native:
    vcvtsi2ss xmm1, xmm1, r15
bitrate_multiply:
    mov rax, 1111222233341110h ; native bitrate coefficient
    vmulss xmm1, xmm1, dword ptr [rax]
    pop r11
    pop rax
    popfq
    db 0ffh,25h,0,0,0,0
    dq 1111222233342221h
record_bitrate ENDP

; SDK start is asynchronous: its immediate return only acknowledges the request.
; On a failed NotifyStartCapture, cancel our request. No native cap to restore.
record_result PROC
    pushfq
    push rax
    push rdx
    push r10
    push r11
    test al, al
    jz result_done
    test bl, bl
    jz result_done
    mov r11, 1111222233334444h
    mov r10, [r11+32]
    test r10, r10
    jz result_done
    mov rax, 1111222233335555h
    mov rax, [rax]
    cmp [r11+8], rax
    jne result_done
result_clear:
    mov r10, [r11+32]
    mov byte ptr [r10+3], 0
    mov dword ptr [r11+44], 0
    mov qword ptr [r11+32], 0
    mov dword ptr [r11+40], 0
    mov dword ptr [r11+68], 1
result_done:
    pop r11
    pop r10
    pop rdx
    pop rax
    popfq
    mov ecx, ebx
    not cl
    test cl, al
    db 0ffh,25h,0,0,0,0
    dq 1111222233343332h
record_result ENDP

; 验证当前录制对象与本地角色，不写原生全局时长，也不改游戏计时器。
; RAX 返回本段秒数的地址；未接管时返回原生上限地址。
duration_source PROC
    mov rax, 1111222233344443h
    mov r11, 1111222233334444h
    cmp [r11+32], rdi
    jne duration_return
    cmp dword ptr [r11+44], 1
    jne duration_return
    mov rax, 1111222233335555h
    cmp [rax], rsi
    jne duration_native
    cmp [r11+8], rsi
    jne duration_native
    mov rax, [rsi+330h]
    test rax, rax
    jz duration_native
    add rax, 30h
    cmp [r11+16], rax
    jne duration_native
    mov rax, [rsi+1c0h]
    cmp [r11+24], rax
    jne duration_native
    mov eax, [r11+120]
    cmp eax, 3600
    je duration_custom
    cmp eax, 7200
    je duration_custom
    cmp eax, 10800
    je duration_custom
    cmp eax, 21600
    je duration_custom
    cmp eax, 43200
    je duration_custom
duration_native:
    mov rax, 1111222233344443h
duration_return:
    ret
duration_custom:
    ; 独立浮点槽供三处原生读取共用，保留 XMM 上半部分的原生语义。
    vcvtsi2ss xmm15, xmm15, eax
    vmovss dword ptr [r11+124], xmm15
    lea rax, [r11+124]
    ret
duration_source ENDP

record_duration PROC
    push rax
    push r11
    sub rsp, 18h
    vmovdqu xmmword ptr [rsp], xmm15
    call duration_source
    vucomiss xmm0, dword ptr [rax]
    vmovdqu xmm15, xmmword ptr [rsp]
    lea rsp, [rsp+18h]
    pop r11
    pop rax
    db 0ffh,25h,0,0,0,0
    dq 1111222233345554h
record_duration ENDP

record_progress PROC
    pushfq
    push rax
    push r11
    sub rsp, 10h
    vmovdqu xmmword ptr [rsp], xmm15
    call duration_source
    vmovss xmm2, dword ptr [rax]
    vmovdqu xmm15, xmmword ptr [rsp]
    add rsp, 10h
    pop r11
    pop rax
    popfq
    db 0ffh,25h,0,0,0,0
    dq 1111222233346665h
record_progress ENDP

record_saving PROC
    pushfq
    push rax
    push r11
    sub rsp, 10h
    vmovdqu xmmword ptr [rsp], xmm15
    call duration_source
    vmovss xmm1, dword ptr [rax]
    vmovdqu xmm15, xmmword ptr [rsp]
    add rsp, 10h
    pop r11
    pop rax
    popfq
    db 0ffh,25h,0,0,0,0
    dq 1111222233347776h
record_saving ENDP
END
