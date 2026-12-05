.code
request_bridge PROC
    push rbp
    push rsi
    push r14
    sub rsp, 60h
    mov rbp, rsp
    mov [rbp+38h], rdx
    mov rsi, rcx
    mov r14d, r8d
    mov rax, 1111222233334444h
    call rax
    add rsp, 60h
    pop r14
    pop rsi
    pop rbp
    ret
request_bridge ENDP
crop_bridge PROC
    push rbp
    push rbx
    push rsi
    push rdi
    push r12
    push r13
    push r14
    push r15
    sub rsp, 1c8h
    mov rbp, rsp
    mov rsi, rcx
    mov r15, rdx
    mov r13, r8
    mov r14d, [r13]
    mov ebx, [r13+4]
    mov edi, [r13+8]
    mov r12d, [r13+12]
    mov eax, [r13+16]
    mov [rbp+1b8h], eax
    mov rax, 1111222233334444h
    call rax
    mov [r13+20], r14d
    mov [r13+24], ebx
    add rsp, 1c8h
    pop r15
    pop r14
    pop r13
    pop r12
    pop rdi
    pop rsi
    pop rbx
    pop rbp
    ret
crop_bridge ENDP
END
