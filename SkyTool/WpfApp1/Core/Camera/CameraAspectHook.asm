; Maintained source of CameraAspectHookCode's embedded x64. MASM /c; .text has
; no relocations. Sentinel immediates are rebound by the managed builder.
; Freezes native photo settings, then crops existing pixels before encoding.
.code
request_hook PROC
    pushfq
    push rax
    push rcx
    push rdx
    push r8
    push r9
    push r10
    push r11
    mov r11, 1111222233334444h ; mailbox
    mov qword ptr [r11+32], 0
    mov dword ptr [r11+108], 0
    mov dword ptr [r11+164], 0
    mov rax, 1111222233335555h ; SocialTakeScreenshot return address
    cmp [rbp+38h], rax
    jne request_done
    mov r10, 1111222233336666h ; context global
    mov r10, [r10]
    cmp r10, [r11+8]
    jne request_done
    test r10, r10
    jz request_done
    mov rax, 1111222233337777h ; context type
    cmp [r10], rax
    jne request_done
    cmp rsi, [r11+16]
    jne request_done
    cmp [r10+1c0h], rsi
    jne request_done
    mov rax, [r10+330h]
    test rax, rax
    jz request_done
    add rax, 30h
    cmp rax, [r11+64]
    jne request_done
    mov rdx, 1111222233338888h ; player type
    cmp [rax], rdx
    jne request_done
    cmp byte ptr [rax+0b930h], 1
    jne request_done
    mov rcx, [r10+878h]
    test rcx, rcx
    jz request_done
    mov rcx, [rcx+70h]
    test rcx, rcx
    jz request_done
    cmp [rcx+48h], rax
    jne request_done
    cmp byte ptr [rcx+64h], 1
    jne request_done
    ; Native photography modes: handheld, selfie, tripod and drone. The active
    ; flag and local owner checks above still exclude ordinary/world cameras.
    cmp byte ptr [rcx+38h], 1
    jb request_done
    cmp byte ptr [rcx+38h], 4
    ja request_done
request_camera:
    mov eax, [rsi+17c0h]
    mov ecx, eax
    sub ecx, [r11+24]
    cmp ecx, 120
    ja request_done
    mov rdx, [r11]
    test rdx, rdx
    jz request_done
    mov ecx, [r11+96]
    mov [r11+100], ecx ; freeze quality with this validated local photo
    mov ecx, [r11+104]
    mov [r11+108], ecx ; freeze native photo render scale with the shutter
    mov [r11+80], eax
    mov [r11+32], rdx ; freeze selected ratio at the native shutter request
    ; Freeze the complete immutable scene configuration for this photo. Later
    ; slider/ratio changes cannot alter its filter or bring the framing blur into it.
    mov rdx, [r11+88]
    test rdx, rdx
    jz request_no_filter
    mov rax, [rdx+80]
    mov [rdx+24824], rax
    test rax, rax
    jz request_no_filter
    ; Use the scale from the same immutable set as the photo shaders. External
    ; controls can already contain a newer, still-debounced setting.
    mov ecx, [rax+4]
    and ecx, 3FFFFFFFh ; exclude scene publication flags
    mov [r11+108], ecx
    mov ecx, [rax+156]
    mov [r11+164], ecx ; freeze full scene sampling with the selected publication
    mov ecx, [rax+4]
    and ecx, 3FFFFFFFh ; exclude scene publication flags
    test ecx, ecx
    setnz cl
    movzx ecx, cl
    mov [r11+100], ecx
    mov eax, [r11+80]
    mov [rdx+24832], eax
request_no_filter:
    inc dword ptr [r11+72]
request_done:
    pop r11
    pop r10
    pop r9
    pop r8
    pop rdx
    pop rcx
    pop rax
    popfq
    mov byte ptr [rsi+1086h], 1
    mov [rsi+1087h], r14b
    db 0ffh,25h,0,0,0,0
    dq 1111222233339999h ; continuation
request_hook ENDP

crop_hook PROC
    pushfq
    push rax
    push rcx
    push rdx
    push r8
    push r9
    push r10
    push r11
    push rdi
    push rsi
    push r12
    push r13
    mov r11, 1111222233334444h
    xor r13d, r13d ; default to the original JPEG quality on every rejected path
    mov rax, [r11+16]
    test rax, rax
    jz crop_done
    add rax, 52640h
    cmp rax, rsi
    jne crop_done
    mov r10, [r11+32]
    test r10, r10
    jz crop_done
    mov qword ptr [r11+32], 0 ; one capture only, including rejected buffers
    mov rax, 1111222233336666h
    mov rax, [rax]
    cmp rax, [r11+8]
    jne crop_done
    test rax, rax
    jz crop_done
    mov rdx, [r11+16]
    cmp [rax+1c0h], rdx
    jne crop_done
    mov ecx, [rdx+17c0h]
    sub ecx, [r11+80]
    cmp ecx, 120
    ja crop_done
    test byte ptr [rbp+1b8h], 8 ; original game's screenshot flag
    jz crop_done
    cmp r15, 10000h
    jb crop_done
    cmp r14d, 8
    jb crop_done
    cmp r14d, 16384
    ja crop_done
    cmp ebx, 8
    jb crop_done
    cmp ebx, 16384
    ja crop_done
    test edi, edi
    jz crop_done
    cmp edi, 16
    ja crop_done
    lea eax, [rdi-1]
    test eax, edi
    jnz crop_done ; bytes per pixel: 1, 2, 4, 8 or 16
    mov eax, r14d
    imul rax, rbx
    imul rax, rdi
    mov edx, r12d ; allocated pixel bytes at this native call site
    cmp rax, rdx
    ja crop_done
    mov r13d, [r11+100] ; valid native photo, including full-frame requests
    mov ecx, r10d ; numerator
    shr r10, 32
    mov r9d, r10d ; denominator
    test ecx, ecx
    jz crop_done
    cmp ecx, 32
    ja crop_done
    test r9d, r9d
    jz crop_done
    cmp r9d, 32
    ja crop_done
    mov eax, r14d
    xor edx, edx
    div ecx
    mov r10d, eax
    mov eax, ebx
    xor edx, edx
    div r9d
    cmp eax, r10d
    cmova eax, r10d
    test eax, eax
    jz crop_done
    imul ecx, eax ; cropped width
    imul r9d, eax ; cropped height
    mov [r11+40], r14d
    mov [r11+44], ebx
    mov [r11+48], ecx
    mov [r11+52], r9d
    mov r8d, r14d
    imul r8, rdi ; source stride
    mov eax, ebx
    sub eax, r9d
    shr eax, 1
    imul rax, r8 ; y * source stride
    mov edx, r14d
    sub edx, ecx
    shr edx, 1
    imul rdx, rdi ; x * bytes per pixel
    add rax, rdx
    lea rsi, [r15+rax]
    mov r14d, ecx
    mov ebx, r9d
    mov r10d, ecx
    imul r10, rdi ; destination stride
    sub r8, r10 ; skip discarded columns after each copied row
    mov rdi, r15 ; retain the original allocation for native freeing
    cld
crop_row:
    mov rcx, r10
    rep movsb ; overlapping move is safe: destination <= source on every row
    add rsi, r8
    dec r9d
    jnz crop_row
    inc dword ptr [r11+56]
crop_done:
    mov rax, [rsp+16] ; saved original rsi: the native encoding owner
    mov rax, [rax+10h]
    mov dword ptr [rax+0e0h], 42b80000h ; native JPEG quality 92
    test r13d, r13d
    jz crop_quality_done
    mov dword ptr [rax+0e0h], 42c80000h ; full JPEG quality 100, no re-encoding
crop_quality_done:
    pop r13
    pop r12
    pop rsi
    pop rdi
    pop r11
    pop r10
    pop r9
    pop r8
    pop rdx
    pop rcx
    pop rax
    popfq
    mov rax, [rsi+10h]
    db 0ffh,25h,0,0,0,0
    dq 1111222233339999h
crop_hook ENDP
END
