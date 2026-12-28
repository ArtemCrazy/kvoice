#import <CoreAudio/CoreAudio.h>

// Only restore controls on the exact output device that we changed.
typedef struct {
    AudioDeviceID device;
    AudioObjectPropertyAddress property;
    Float32 previous;
    BOOL changed;
} PlaybackMute;

static BOOL silenceControl(PlaybackMute *state,AudioObjectPropertySelector selector) {
    AudioObjectPropertyAddress property={selector,kAudioObjectPropertyScopeOutput,kAudioObjectPropertyElementMain};
    Boolean writable=0;
    if(AudioObjectIsPropertySettable(state->device,&property,&writable) || !writable)return NO;
    UInt32 size=sizeof(UInt32);
    UInt32 mute=0;
    Float32 volume=0;
    BOOL isMute=selector==kAudioDevicePropertyMute;
    void *value=isMute?(void *)&mute:(void *)&volume;
    if(AudioObjectGetPropertyData(state->device,&property,0,NULL,&size,value))return NO;
    if((isMute && mute) || (!isMute && volume==0))return YES;
    state->previous=volume;
    state->property=property;
    mute=1;volume=0;
    state->changed=!AudioObjectSetPropertyData(state->device,&property,0,NULL,size,value);
    return state->changed;
}
static void silenceOutput(PlaybackMute *state) {
    if(state->changed)return;
    AudioObjectPropertyAddress address={kAudioHardwarePropertyDefaultOutputDevice,kAudioObjectPropertyScopeGlobal,kAudioObjectPropertyElementMain};
    UInt32 size=sizeof(state->device);
    if(AudioObjectGetPropertyData(kAudioObjectSystemObject,&address,0,NULL,&size,&state->device))return;
    if(!silenceControl(state,kAudioDevicePropertyMute))silenceControl(state,kAudioDevicePropertyVolumeScalar);
}
static void restoreOutput(PlaybackMute *state) {
    if(!state->changed)return;
    state->changed=NO;
    UInt32 size=sizeof(UInt32);
    if(state->property.mSelector==kAudioDevicePropertyMute) {
        UInt32 unmuted=0;
        AudioObjectSetPropertyData(state->device,&state->property,0,NULL,size,&unmuted);
    } else {
        Float32 current=0;
        if(!AudioObjectGetPropertyData(state->device,&state->property,0,NULL,&size,&current) && current==0)
            AudioObjectSetPropertyData(state->device,&state->property,0,NULL,size,&state->previous);
    }
}
